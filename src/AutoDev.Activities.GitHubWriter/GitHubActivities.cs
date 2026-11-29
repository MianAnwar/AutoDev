using System.Collections.Concurrent;
using System.Text;
using AutoDev.Activities.GitHubWriter.Api;
using AutoDev.Activities.GitHubWriter.Changesets;
using AutoDev.Activities.GitHubWriter.Text;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Idempotency;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Data.Outbound;
using AutoDev.GitHubApps.Directory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.GitHubWriter;

/// <summary>
/// The Writer App activities on <c>autodev.github-write</c> (spec Sections 2.3 rows 29 to 33, 8.6, 10.4 and 10.6). It
/// pushes only to the bot-org fork, opens cross-repo draft PRs, never force-pushes and ledgers every write.
/// </summary>
public sealed class GitHubActivities(
    IGitHubWriteApi github,
    IArtifactStore artifacts,
    IIdempotencyStore idempotency,
    ILedgerStore ledger,
    IPrincipalDirectory directory,
    IKillSwitchStore killSwitches,
    IOutboundPostStore posts,
    IOptions<GitHubWriterOptions> options,
    TimeProvider time,
    ILogger<GitHubActivities> logger) : IGitHubActivities
{
    private const string Actor = "autodev-github-writer";
    private static readonly TimeSpan KeepResults = TimeSpan.FromDays(90);
    private static readonly ConcurrentDictionary<string, string> LastETags = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<PrState> FetchPrStateAsync(PrRef pr)
    {
        CancellationToken ct = ActivityFailures.Token;
        try
        {
            PullRequestInfo info = await github.GetPullRequestAsync(pr.Repo, pr.Number, ct);
            CiStatusInfo? ci = info.HeadSha.Length > 0 ? await github.GetLatestCiAsync(pr.Repo, info.HeadSha, ct) : null;
            string etag = info.ETag ?? "";
            string key = $"{pr.Repo.FullName()}#{pr.Number}";
            bool notModified = etag.Length > 0 && LastETags.TryGetValue(key, out string? previous) && previous == etag;
            LastETags[key] = etag;
            PrLifecycle state = info.Merged ? PrLifecycle.Merged : info.State == "closed" ? PrLifecycle.Closed : PrLifecycle.Open;
            return new PrState(pr with { HeadOwner = info.HeadOwner, HeadBranch = info.HeadRef }, state, info.Draft, info.HeadSha, info.BaseSha, etag,
                notModified, ci?.Conclusion, ci?.SuiteId, info.UpdatedAt);
        }
        catch (Exception e)
        {
            throw GitHubErrors.Map(e);
        }
    }

    /// <inheritdoc />
    public async Task<CommitResult> CreateBranchAndCommitAsync(CommitRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        string caseId = request.Trailers.CaseId;
        if (request.Branch != IdempotencyKeys.Branch(caseId, request.Trailers.PlanVersion) || !IsBotOrg(request.ForkOwner))
            throw ActivityFailures.NonRetryable(ErrorTypes.GitHubUnprocessable);
        if (request.Lease.ExpiresAt <= time.GetUtcNow()) throw ActivityFailures.NonRetryable(ErrorTypes.LeaseExpired);
        await EnsureNotFrozenAsync(request.Scope.Tenant, request.Pin.Repo, ct);

        string key = $"github:commit:{caseId}:{request.Branch}:{request.ChangesetRef.Sha256}:{request.ExpectedParentSha}";
        if (await idempotency.TryGetAsync<CommitResult>(key, ct) is { } recorded) return recorded with { AlreadyExisted = true };

        try
        {
            var fork = new RepoId(request.ForkOwner, request.Pin.Repo.Name);
            string? head = await github.GetBranchHeadAsync(fork, request.Branch, ct);
            // A new branch starts at the pinned base; an existing one must still be at the recorded parent (Section 10.4).
            if (head is null && request.ExpectedParentSha != request.Pin.BaseSha) throw Mismatch(caseId, request.Branch, "new_branch_not_at_base");

            GitCommitInfo parent = await github.GetCommitAsync(fork, request.ExpectedParentSha, ct);
            string diff = Encoding.UTF8.GetString(await artifacts.GetContentAsync(request.ChangesetRef, ct));
            string treeSha = await BuildTreeAsync(fork, parent, UnifiedDiff.Parse(diff), ct);

            if (head is not null && head != request.ExpectedParentSha)
            {
                // A retry after a push whose result was not recorded: the head is our commit (same tree, same parent).
                GitCommitInfo current = await github.GetCommitAsync(fork, head, ct);
                if (current.TreeSha == treeSha && current.Parents.SequenceEqual([request.ExpectedParentSha]))
                    return await RecordCommitAsync(key, request, new CommitResult(request.Branch, head, treeSha, true), ct);
                throw Mismatch(caseId, request.Branch, "head_moved");
            }

            string message = await CommitMessageAsync(request.Trailers, ct);
            string commitSha = await github.CreateCommitAsync(fork, message, treeSha, request.ExpectedParentSha, ct);
            bool moved = head is null
                ? await github.TryCreateBranchAsync(fork, request.Branch, commitSha, ct)
                : await github.TryFastForwardBranchAsync(fork, request.Branch, commitSha, ct);
            string? after = await github.GetBranchHeadAsync(fork, request.Branch, ct);
            if (!moved || after != commitSha) throw Mismatch(caseId, request.Branch, "ref_not_updated");

            return await RecordCommitAsync(key, request, new CommitResult(request.Branch, commitSha, treeSha, false), ct);
        }
        catch (ChangesetException e)
        {
            throw Mismatch(caseId, request.Branch, e.ReasonCode);
        }
        catch (Exception e)
        {
            throw GitHubErrors.Map(e);
        }
    }

    /// <inheritdoc />
    public async Task<PrRef> OpenDraftPullRequestAsync(OpenPrRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        if (!IsBotOrg(request.HeadOwner)) throw ActivityFailures.NonRetryable(ErrorTypes.GitHubUnprocessable);
        await EnsureNotFrozenAsync(request.Scope.Tenant, request.Target, ct);
        try
        {
            PullRequestInfo? pr = await github.FindOpenPullRequestAsync(request.Target, request.HeadOwner, request.HeadBranch, ct);
            bool existed = pr is not null;
            if (pr is null)
            {
                (string title, string body) = await RenderPrAsync(request.NarrativeRef, request.ProvenanceRef, ct);
                pr = await github.TryCreateDraftPullRequestAsync(request.Target, title, body, request.HeadOwner, request.HeadBranch, request.BaseBranch, ct)
                    ?? await github.FindOpenPullRequestAsync(request.Target, request.HeadOwner, request.HeadBranch, ct)
                    ?? throw ActivityFailures.Retryable(ErrorTypes.GitHubUnprocessable);   // 422 "already exists" but not yet listed
                await RecordPostAsync(request.Scope.Tenant, request.Scope.CaseId, $"github:pr-opened:{request.HeadBranch}", OutboundTarget.PrBody,
                    $"github:{request.Target.FullName()}#{pr.Number}", title + "\n" + body, request.NarrativeRef, ct);
            }

            await github.AddLabelsAsync(request.Target, pr.Number, request.Labels, ct);
            var opened = new PrRef(request.Target, pr.Number, request.HeadOwner, request.HeadBranch);
            if (request.Supersedes is { } old && old.Number != pr.Number)
            {
                // TODO(spec §10.4): closing the superseded PR needs a state PATCH that the proxy allowlist does not grant; it is commented instead.
                await PostCommentOnceAsync(old, request.Scope.CaseId, $"superseded-by:{pr.Number}", PrCommentKind.Superseded, ct);
            }
            await AppendAsync(request.Scope.Tenant, request.Scope.CaseId, $"github:pr-opened:{request.HeadBranch}", "github.pr.opened", $"{request.Target.FullName()}#{pr.Number}", ct);
            logger.PrOpened(request.Scope.CaseId, pr.Number, existed);
            return opened;
        }
        catch (Exception e)
        {
            throw GitHubErrors.Map(e);
        }
    }

    /// <inheritdoc />
    public async Task UpdatePullRequestAsync(PrUpdateRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        try
        {
            await EnsureNotFrozenAsync(request.Scope.Tenant, request.Pr.Repo, ct);
            // The proxy allows PATCH only on AutoDev-authored PRs whose head is in the bot-org fork (Section 3.1); check it here too.
            PullRequestInfo current = await github.GetPullRequestAsync(request.Pr.Repo, request.Pr.Number, ct);
            if (!IsBotOrg(current.HeadOwner) || !current.HeadRef.StartsWith($"autodev/{request.Scope.CaseId}/", StringComparison.Ordinal))
                throw ActivityFailures.NonRetryable(ErrorTypes.GitHubUnprocessable);
            (string title, string body) = await RenderPrAsync(request.NarrativeRef, request.ProvenanceRef, ct);
            await github.UpdatePullRequestAsync(request.Pr.Repo, request.Pr.Number, title, body, ct);
            await AppendAsync(request.Scope.Tenant, request.Scope.CaseId, $"github:pr-updated:{request.NarrativeRef.Sha256}", "github.pr.updated",
                $"{request.Pr.Repo.FullName()}#{request.Pr.Number}", ct);
            await RecordPostAsync(request.Scope.Tenant, request.Scope.CaseId, $"github:pr-updated:{request.Pr.Number}:{request.NarrativeRef.Sha256}:{request.ProvenanceRef.Sha256}",
                OutboundTarget.PrBody, $"github:{request.Pr.Repo.FullName()}#{request.Pr.Number}", title + "\n" + body, request.NarrativeRef, ct);
        }
        catch (Exception e)
        {
            throw GitHubErrors.Map(e);
        }
    }

    /// <inheritdoc />
    public async Task<ReviewerResult> RequestReviewersAsync(ReviewerRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        try
        {
            await EnsureNotFrozenAsync(options.Value.Tenant, request.Pr.Repo, ct);
            var logins = new List<string>();
            foreach (string oid in request.ReviewerOids)
            {
                if (await directory.FindAsync(oid, ct) is { GitHubLogin: { Length: > 0 } login }) logins.Add(login);
            }

            ReviewerFallback fallback = ReviewerFallback.None;
            bool requested = await github.TryRequestReviewersAsync(request.Pr.Repo, request.Pr.Number, logins, request.TeamSlugs, ct);
            if (!requested && request.TeamSlugs.Count > 0)
            {
                fallback = ReviewerFallback.TeamReviewers;
                requested = await github.TryRequestReviewersAsync(request.Pr.Repo, request.Pr.Number, [], request.TeamSlugs, ct);
            }
            if (!requested)
            {
                fallback = ReviewerFallback.CommentMention;
                string marker = IdempotencyKeys.PrCommentMarker(request.CaseId, "reviewers-fallback");
                IReadOnlyList<IssueCommentInfo> comments = await github.ListIssueCommentsAsync(request.Pr.Repo, request.Pr.Number, ct);
                if (!comments.Any(c => c.Body.Contains(marker, StringComparison.Ordinal)))
                {
                    var handles = logins.Concat(request.TeamSlugs.Select(t => t.Contains('/') ? t : $"{request.Pr.Repo.Owner}/{t}")).ToList();
                    string text = PrTemplates.ReviewerFallback(request.CaseId, handles);
                    long id = await github.CreateIssueCommentAsync(request.Pr.Repo, request.Pr.Number, text, ct);
                    await RecordPostAsync(options.Value.Tenant, request.CaseId, $"github:comment:{request.Pr.Number}:reviewers-fallback", OutboundTarget.PrComment,
                        CommentLocation(request.Pr, id), text, null, ct);
                }
            }
            if (fallback != ReviewerFallback.None) logger.ReviewerFallback(request.Pr.Number, fallback.ToString());
            await AppendAsync(options.Value.Tenant, request.CaseId, $"github:reviewers:{request.Pr.Number}:{fallback}", "github.reviewers.requested",
                $"{request.Pr.Repo.FullName()}#{request.Pr.Number}", ct);
            return new ReviewerResult(requested, fallback);
        }
        catch (Exception e)
        {
            throw GitHubErrors.Map(e);
        }
    }

    /// <inheritdoc />
    public async Task<PrCommentRef> PostPrCommentAsync(PrCommentRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        try
        {
            return await PostCommentOnceAsync(request.Pr, request.CaseId, request.EventKey, request.Kind, ct);
        }
        catch (Exception e)
        {
            throw GitHubErrors.Map(e);
        }
    }

    /// <inheritdoc />
    public async Task AddPrLabelsAsync(PrLabelRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        try
        {
            await github.AddLabelsAsync(request.Pr.Repo, request.Pr.Number, request.Labels, ct);
            await AppendAsync(options.Value.Tenant, request.CaseId, $"github:labels:{request.Pr.Number}:{string.Join(',', request.Labels.Order(StringComparer.Ordinal))}",
                "github.labels.added", $"{request.Pr.Repo.FullName()}#{request.Pr.Number}", ct);
        }
        catch (Exception e)
        {
            throw GitHubErrors.Map(e);
        }
    }

    /// <inheritdoc />
    public async Task<PrCommentRef> RequestCiRerunAsync(CiRerunRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        try
        {
            await EnsureNotFrozenAsync(options.Value.Tenant, request.Pr.Repo, ct);
            string marker = IdempotencyKeys.CiRerunMarker(request.CaseId, request.RunId);
            IReadOnlyList<IssueCommentInfo> comments = await github.ListIssueCommentsAsync(request.Pr.Repo, request.Pr.Number, ct);
            if (comments.FirstOrDefault(c => c.Body.Contains(marker, StringComparison.Ordinal)) is { } existing) return new PrCommentRef(existing.Id, true);

            // Only the case owner is asked (Section 8.6); AutoDev has no Actions permission and never re-runs CI itself.
            PrincipalRecord owner = await directory.FindAsync(request.CaseOwnerOid, ct) ?? throw ActivityFailures.NonRetryable(ErrorTypes.GitHubUnprocessable);
            if (string.IsNullOrEmpty(owner.GitHubLogin)) throw ActivityFailures.NonRetryable(ErrorTypes.GitHubUnprocessable);
            string text = PrTemplates.CiRerun(request.CaseId, request.RunId, owner.GitHubLogin);
            long id = await github.CreateIssueCommentAsync(request.Pr.Repo, request.Pr.Number, text, ct);
            await RecordPostAsync(options.Value.Tenant, request.CaseId, $"github:ci-rerun:{request.RunId}", OutboundTarget.PrComment, CommentLocation(request.Pr, id), text, null, ct);
            await AppendAsync(options.Value.Tenant, request.CaseId, $"github:ci-rerun:{request.RunId}", "github.ci_rerun.requested", $"{request.Pr.Repo.FullName()}#{request.Pr.Number}", ct);
            logger.CiRerunRequested(request.CaseId, request.RunId);
            return new PrCommentRef(id, false);
        }
        catch (Exception e)
        {
            throw GitHubErrors.Map(e);
        }
    }

    private async Task<PrCommentRef> PostCommentOnceAsync(PrRef pr, string caseId, string eventKey, PrCommentKind kind, CancellationToken ct)
    {
        string marker = IdempotencyKeys.PrCommentMarker(caseId, eventKey);
        IReadOnlyList<IssueCommentInfo> comments = await github.ListIssueCommentsAsync(pr.Repo, pr.Number, ct);
        if (comments.FirstOrDefault(c => c.Body.Contains(marker, StringComparison.Ordinal)) is { } existing) return new PrCommentRef(existing.Id, true);
        string text = PrTemplates.Comment(kind, caseId, eventKey);
        long id = await github.CreateIssueCommentAsync(pr.Repo, pr.Number, text, ct);
        await AppendAsync(options.Value.Tenant, caseId, $"github:comment:{eventKey}", "github.comment.posted", $"{pr.Repo.FullName()}#{pr.Number}", ct);
        await RecordPostAsync(options.Value.Tenant, caseId, $"github:comment:{eventKey}", OutboundTarget.PrComment, CommentLocation(pr, id), text, null, ct);
        return new PrCommentRef(id, false);
    }

    private async Task<string> BuildTreeAsync(RepoId fork, GitCommitInfo parent, IReadOnlyList<FilePatch> patches, CancellationToken ct)
    {
        var changes = new List<TreeChange>();
        foreach (FilePatch patch in patches)
        {
            byte[]? original = await github.GetFileAsync(fork, patch.Path, parent.Sha, ct);
            byte[]? updated = UnifiedDiff.Apply(patch, original);
            string? blob = updated is null ? null : await github.CreateBlobAsync(fork, updated, ct);
            changes.Add(new TreeChange(patch.Path, patch.Mode, blob));
        }
        return await github.CreateTreeAsync(fork, parent.TreeSha, changes, ct);
    }

    private async Task<string> CommitMessageAsync(CommitTrailers trailers, CancellationToken ct)
    {
        string requestedBy = await UpnAsync(trailers.RequestedByOid, ct);
        var approvedBy = new List<string>();
        foreach (string oid in trailers.ApprovedByOids) approvedBy.Add(await UpnAsync(oid, ct));
        return PrTemplates.CommitMessage(trailers, requestedBy, approvedBy);
    }

    private async Task<string> UpnAsync(string oid, CancellationToken ct) =>
        (await directory.FindAsync(oid, ct))?.Upn ?? throw ActivityFailures.NonRetryable(ErrorTypes.GitHubUnprocessable);

    private async Task<(string Title, string Body)> RenderPrAsync(ArtifactRef narrativeRef, ArtifactRef provenanceRef, CancellationToken ct)
    {
        string narrative = Encoding.UTF8.GetString(await artifacts.GetContentAsync(narrativeRef, ct));
        string provenance = Encoding.UTF8.GetString(await artifacts.GetContentAsync(provenanceRef, ct));
        return (PrTemplates.Title(narrative), PrTemplates.Body(narrative, provenance));
    }

    private async Task<CommitResult> RecordCommitAsync(string key, CommitRequest request, CommitResult result, CancellationToken ct)
    {
        DateTimeOffset now = time.GetUtcNow();
        CommitResult stored = await idempotency.PutIfAbsentAsync(key, "github.commit", result, now, now + KeepResults, ct);
        string location = $"{request.ForkOwner}/{request.Pin.Repo.Name}@{result.CommitSha}";
        await AppendAsync(request.Scope.Tenant, request.Trailers.CaseId, $"github:commit:{result.CommitSha}", "github.commit.created", location, ct);
        // The commit is egress too: the sweep re-scans what it added from the changeset (Section 6.4, finding HYG-2).
        await posts.RecordAsync(new OutboundPost(request.Scope.Tenant, request.Trailers.CaseId, $"github:commit:{result.CommitSha}", OutboundTarget.Commit,
            $"github:{location}", request.ChangesetRef.Sha256, now, request.ChangesetRef), ct);
        logger.CommitCreated(request.Trailers.CaseId, request.Branch, stored.CommitSha, result.AlreadyExisted);
        return stored with { AlreadyExisted = result.AlreadyExisted };
    }

    private Exception Mismatch(string caseId, string branch, string reasonCode)
    {
        logger.HeadMismatch(caseId, branch, reasonCode);
        return ActivityFailures.NonRetryable(ErrorTypes.HeadMismatch);
    }

    // K2 freezes GitHub writes (Section 8.7); the Stopped comment and the autodev:stopped label stay allowed as status notices.
    private async Task EnsureNotFrozenAsync(string tenant, RepoId repo, CancellationToken ct)
    {
        IReadOnlyList<KillSwitchState> active = await killSwitches.GetActiveAsync(ct);
        if (KillSwitchScopes.Applicable(active, new ControlStateRequest(tenant, repo)).Any(k => k.Level >= PauseLevel.K2))
            throw ActivityFailures.NonRetryable(ErrorTypes.KillSwitchEngaged);
    }

    // What was posted where, for the outbound PHI sweep (Section 6.4): location and content hash, never the text.
    private Task<bool> RecordPostAsync(string tenant, string caseId, string eventKey, OutboundTarget target, string location, string text, ArtifactRef? source,
        CancellationToken ct) =>
        posts.RecordAsync(new OutboundPost(tenant, caseId, eventKey, target, location, LedgerHasher.Sha256Hex(text), time.GetUtcNow(), source), ct);

    private static string CommentLocation(PrRef pr, long commentId) => $"github:{pr.Repo.FullName()}#{pr.Number}/comment/{commentId}";

    private bool IsBotOrg(string owner) => string.Equals(owner, options.Value.BotOrg, StringComparison.OrdinalIgnoreCase);

    private Task<LedgerReceipt> AppendAsync(string tenant, string caseId, string eventKey, string action, string objectRef, CancellationToken ct) =>
        ledger.AppendAsync(new LedgerEventInput(tenant, caseId, eventKey, ActorKind.System, Actor, action, objectRef, null, null, null, null, time.GetUtcNow()), ct);
}
