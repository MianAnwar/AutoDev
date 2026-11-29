using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoDev.Activities.Integrations.Artifacts;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Activities.Integrations.Ingest;
using AutoDev.Activities.Integrations.Jira;
using AutoDev.Activities.Integrations.Repo;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Model;
using AutoDev.Data.Cases;
using AutoDev.GitHubApps.Directory;
using AutoDev.Policy.Paths;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Integrations.WorkContext;

/// <summary>
/// Other work in flight (spec Sections 2.3 rows 8, 22a, 30 and 31, 6.1, 8.5): duplicate candidates retrieved by code,
/// overlapping cases, leases, soft claims and PRs, <c>/autodev revise</c> handling, where only an eligible reviewer's
/// comments since the last AutoDev push enter <c>revision.request</c>, each through the redaction chain, and the CI
/// summary for <c>ci-triage</c>. Candidate text and log excerpts are redacted, capped and fenced as untrusted.
/// </summary>
public sealed class WorkContextActivities(
    IJiraClient jira,
    ICaseReadModel cases,
    IRepoCoordinatorClient coordinator,
    IGitHubReader github,
    IPrincipalDirectory directory,
    IngestActivities ingest,
    ArtifactWriter artifacts,
    IOptions<WorkContextOptions> options) : IWorkContextActivities
{
    /// <summary>At most this many candidates go to <c>duplicate-judge</c>.</summary>
    public const int MaxCandidates = 10;

    /// <summary>At most this many review threads are ingested per revision round.</summary>
    public const int MaxThreads = 20;

    /// <summary>Candidate text is capped at this many characters each (Section 5.2, duplicate-judge).</summary>
    public const int CandidateChars = 2_000;

    /// <summary>At most this many failed jobs are read per CI run.</summary>
    public const int MaxCiJobs = 10;

    /// <inheritdoc />
    public async Task<DuplicateCandidates> SearchDuplicateCandidatesAsync(DuplicateSearchRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        BriefFields brief;
        using (JsonDocument document = await artifacts.ReadJsonAsync(request.BriefRef, ct)) brief = BriefFields.From(document.RootElement);
        string? project = request.Repo is { } repo && options.Value.JiraProjects.TryGetValue(repo.FullName(), out string? p) ? p : options.Value.DefaultJiraProject;
        string summary = brief.Summary ?? "";
        string terms = TextSimilarity.SearchTerms(summary);
        if (project is null || terms.Length == 0) return new DuplicateCandidates([]);

        IReadOnlyList<JiraIssueSummary> issues = await JiraAsync(() => jira.SearchTextAsync(project, terms, MaxCandidates * 2, ct));
        var scored = issues
            .Select(i => (Candidate: new DuplicateCandidate(i.Key, "jira", Math.Round(TextSimilarity.Jaccard(summary, i.Summary), 3)), i.Summary))
            .OrderByDescending(c => c.Candidate.Score).ThenBy(c => c.Candidate.Ref, StringComparer.Ordinal).Take(MaxCandidates).ToList();
        // TODO(spec §2.3): open AutoDev cases join the candidates once briefs are indexed for search.
        if (scored.Count == 0) return new DuplicateCandidates([]);
        ArtifactRef text = await WriteCandidatesAsync(request.Scope, scored.Select(c => new CandidateText(c.Candidate.Ref, c.Candidate.Source, c.Candidate.Score, null,
            Fence("jira", c.Candidate.Ref, c.Summary))).ToList(), [request.BriefRef], ct);
        return new DuplicateCandidates(scored.Select(c => c.Candidate).ToList(), text);
    }

    /// <inheritdoc />
    public async Task<OverlapReport> FindOverlappingWorkAsync(OverlapRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        string self = WorkflowIds.Case(request.Scope.CaseId);
        var items = new List<OverlapItem>();

        if (await coordinator.GetLeasesAsync(WorkflowIds.RepoCoordinator(request.Repo), ct) is { } view)
        {
            foreach (LeaseRecord lease in view.Leases.Where(l => l.CaseWorkflowId != self))
                AddIfOverlap(items, OverlapKind.OpenCase, lease.CaseWorkflowId, lease.Paths, request.PlannedPaths);
            foreach (SoftClaim claim in view.Claims.Where(c => c.CaseWorkflowId != self))
                AddIfOverlap(items, OverlapKind.SoftClaim, claim.Pr is { } pr ? $"{pr.Repo.FullName()}#{pr.Number}" : claim.CaseWorkflowId, claim.Paths, request.PlannedPaths);
        }
        foreach (OpenPullRequest pr in await github.ListOpenPullRequestsAsync(request.Repo, 30, ct))
        {
            bool ours = string.Equals(pr.HeadOwner, options.Value.BotOrg, StringComparison.OrdinalIgnoreCase) && pr.HeadRef.StartsWith($"autodev/{request.Scope.CaseId}/", StringComparison.Ordinal);
            if (!ours) AddIfOverlap(items, OverlapKind.OpenPr, $"{request.Repo.FullName()}#{pr.Number}", pr.Files, request.PlannedPaths);
        }
        if (request.JiraKey is { } jiraKey)
        {
            foreach (CaseStatus other in await cases.ListAsync(request.Scope.Tenant, null, 500, ct))
            {
                if (other.CaseId != request.Scope.CaseId && other.JiraKey == jiraKey && !other.State.IsTerminal())
                    items.Add(new OverlapItem(OverlapKind.JiraLink, other.CaseId, []));
            }
        }
        if (items.Count == 0) return new OverlapReport(false, items);

        // The banner (IDs and paths only) and, for other AutoDev cases, candidates for the duplicate-judge re-run.
        ArtifactRef report = await artifacts.PutJsonAsync(request.Scope, ArtifactTypes.OverlapReport, "FindOverlappingWork",
            new { items = items.Select(i => new { kind = i.Kind.ToString(), @ref = i.Ref, paths = i.Paths }) }, [request.BriefRef], cancellationToken: ct);
        var candidates = new List<CandidateText>();
        foreach (OverlapItem item in items.Where(i => i.Kind is OverlapKind.OpenCase or OverlapKind.JiraLink or OverlapKind.SoftClaim).Take(MaxCandidates))
        {
            if (CaseIdOf(item.Ref) is not { } caseId || candidates.Any(c => c.Ref == caseId)) continue;
            // Another case's brief lives in its own scope; its Jira issue (labelled with the case ID) gives the summary.
            IReadOnlyList<JiraIssueSummary> issue = await JiraAsync(() => jira.SearchByLabelAsync(IdempotencyKeys.JiraLabel(caseId), null, ct));
            candidates.Add(new CandidateText(caseId, "case", null, item.Paths, Fence("case", caseId, issue.FirstOrDefault()?.Summary ?? "")));
        }
        ArtifactRef? candidatesRef = candidates.Count == 0 ? null : await WriteCandidatesAsync(request.Scope, candidates, [request.BriefRef, report], ct);
        return new OverlapReport(true, items, report, candidatesRef);
    }

    /// <inheritdoc />
    public async Task<ReviewComments> CollectReviewCommentsAsync(ReviewCommentsRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        GitHubComment? command = await github.GetIssueCommentAsync(request.Pr.Repo, request.CommentId, ct);
        if (command is null || !command.Body.TrimStart().StartsWith("/autodev revise", StringComparison.OrdinalIgnoreCase)) return Rejected("not_found");
        if (!string.Equals(command.AuthorLogin, request.RequestedByLogin, StringComparison.OrdinalIgnoreCase)) return Rejected("not_eligible");
        if (command.CreatedAt <= request.LastAutoDevPushAt) return Rejected("before_last_push");

        PrincipalRecord? requester = await directory.FindByGitHubLoginAsync(command.AuthorLogin, ct);
        if (requester is null || !await IsCodeOwnerAsync(request, command.AuthorLogin, ct)) return Rejected("not_eligible");

        string bodySha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(command.Body)));
        // TODO(spec §6.1): "unresolved" needs the GraphQL reviewThreads.isResolved field; REST review comments since the last push are used.
        IEnumerable<GitHubComment> threads = (await github.ListReviewCommentsAsync(request.Pr.Repo, request.Pr.Number, ct))
            .Where(c => string.Equals(c.AuthorLogin, command.AuthorLogin, StringComparison.OrdinalIgnoreCase) && c.CreatedAt > request.LastAutoDevPushAt)
            .OrderBy(c => c.CreatedAt).Take(MaxThreads - 1);
        var redacted = new List<RedactionResult>();
        var paths = new List<IReadOnlyList<string>>();
        foreach (GitHubComment comment in new[] { command }.Concat(threads))
        {
            byte[] raw = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { comment = new { id = comment.Id, path = comment.Path, body = comment.Body } }));
            ArtifactRef rawRef = await artifacts.PutAsync(request.Scope, ArtifactTypes.ChatRawEvent, "CollectReviewComments", raw, null, DataClasses.RawChat, phi: true,
                redaction: "raw", cancellationToken: ct);
            redacted.Add(await ingest.RedactTextAsync(request.Scope, rawRef, HumanTextKind.PrReviewComment, comment.Body, ct));
            // The file a review thread comments on (the command itself is a conversation comment and has none).
            paths.Add(RepoPaths.Normalize(comment.Path) is { } path ? [path] : []);
        }
        return new ReviewComments(true, null, requester.EntraOid, bodySha, redacted, paths);
    }

    /// <inheritdoc />
    public async Task<RevisionRequestResult> BuildRevisionRequestAsync(RevisionBuildRequest request)
    {
        IReadOnlyList<string> scope = request.RequestedPaths.Count > 0 ? request.RequestedPaths : request.ApprovedScope;
        if (!PathScope.IsSubset(scope, request.ApprovedScope)) return new RevisionRequestResult(false, "scope_not_subset", null, scope);
        ArtifactRef revision = await artifacts.PutJsonAsync(request.Scope, ArtifactTypes.RevisionRequest, "BuildRevisionRequest", new
        {
            round = request.Round,
            requestedBy = request.RequestedByOid,
            commentBodySha256 = request.CommentBodySha256,
            commentRefs = request.CommentRefs,
            quarantineRefs = request.QuarantineRefs,
            scopePaths = scope,
        }, [.. request.CommentRefs, .. request.QuarantineRefs], cancellationToken: ActivityFailures.Token);
        return new RevisionRequestResult(true, null, revision, scope);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A run that is missing or belongs to another head is not summarized (<see cref="CiConclusion.Stale"/>, no ref): a
    /// business outcome, not a failure. Failed test names are kept as values only when they look like identifiers.
    /// </remarks>
    public async Task<CiSummaryResult> BuildCiSummaryAsync(CiSummaryRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        RepoId repo = request.Pr.Repo;
        CiRun? run = await github.GetCiRunAsync(repo, request.RunId, ct);
        if (run is null || !string.Equals(run.HeadSha, request.HeadSha, StringComparison.OrdinalIgnoreCase)) return new CiSummaryResult(CiConclusion.Stale, 0, 0);

        CiConclusion conclusion = ConclusionOf(run);
        List<CiJob> failed = (await github.ListCiJobsAsync(repo, request.RunId, ct))
            .Where(j => j.Conclusion is "failure" or "timed_out" or "cancelled").OrderBy(j => j.Id).Take(MaxCiJobs).ToList();
        var jobs = new List<object>();
        var tests = new List<string>();
        int expired = 0;
        foreach (CiJob job in failed)
        {
            string? log = await github.GetCiJobLogAsync(repo, job.Id, ct);
            if (log is null)
            {
                expired++;
                jobs.Add(new { name = Fence("ci-job", Id(job.Id), job.Name), conclusion = job.Conclusion, failedSteps = Steps(job), logExpired = true });
                continue;
            }
            IReadOnlyList<string> jobTests = CiLogs.FailedTests(log);
            tests.AddRange(jobTests.Where(t => !tests.Contains(t, StringComparer.Ordinal)));
            jobs.Add(new
            {
                name = Fence("ci-job", Id(job.Id), job.Name),
                conclusion = job.Conclusion,
                failedSteps = Steps(job),
                failedTests = jobTests,
                excerpt = Fence("ci-log", Id(job.Id), CiLogs.Excerpt(log), CiLogs.ExcerptChars),
            });
        }
        if (failed.Count > 0 && expired == failed.Count) return new CiSummaryResult(conclusion, failed.Count, 0);

        ArtifactRef summary = await artifacts.PutJsonAsync(request.Scope, ArtifactTypes.CiSummary, "BuildCiSummary", new
        {
            repo = repo.FullName(),
            pr = request.Pr.Number,
            runId = request.RunId,
            headSha = run.HeadSha,
            conclusion = conclusion.ToString(),
            failedJobs = jobs,
            failedTests = tests,
        }, null, DataClasses.PiiTokenized, redaction: "tokenized", cancellationToken: ct);
        return new CiSummaryResult(conclusion, failed.Count, tests.Count, summary);
    }

    // Eligible reviewers are CODEOWNERS of the touched paths, directly or through a team (Section 8.5).
    private async Task<bool> IsCodeOwnerAsync(ReviewCommentsRequest request, string login, CancellationToken ct)
    {
        string? text = await github.GetCodeOwnersAsync(request.Pr.Repo, request.LastAutoDevPushSha, ct);
        if (text is null) return false;
        CodeOwners owners = CodeOwners.Parse(text);
        var all = (await github.ListPullRequestFilesAsync(request.Pr.Repo, request.Pr.Number, ct)).SelectMany(owners.OwnersOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (all.Contains(login, StringComparer.OrdinalIgnoreCase)) return true;
        foreach (string team in all.Where(o => o.Contains('/')))
        {
            string[] parts = team.Split('/', 2);
            if (await github.IsTeamMemberAsync(parts[0], parts[1], login, ct)) return true;
        }
        return false;
    }

    private Task<ArtifactRef> WriteCandidatesAsync(ArtifactScope scope, IReadOnlyList<CandidateText> candidates, IReadOnlyList<ArtifactRef> inputs, CancellationToken ct) =>
        artifacts.PutJsonAsync(scope, ArtifactTypes.IntakeDuplicateCandidates, "SearchDuplicateCandidates", new { candidates }, inputs, DataClasses.PiiTokenized,
            redaction: "tokenized", cancellationToken: ct);

    // Untrusted text: redacted (PHI, PII and secrets tokenized), capped, then fenced with datamarking (Section 5.1).
    private static string Fence(string source, string id, string text, int maxChars = CandidateChars)
    {
        try
        {
            return Spotlight.Wrap(source, id, RedactionOutcome.Compute(text).Clean.Text, maxChars);
        }
        catch (RegexMatchTimeoutException)
        {
            throw ActivityFailures.Retryable(ErrorTypes.RedactionUnavailable);
        }
    }

    private static async Task<T> JiraAsync<T>(Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (JiraException e)
        {
            throw e.Retryable ? ActivityFailures.Retryable(e.ErrorType, e.RetryAfter) : ActivityFailures.NonRetryable(e.ErrorType);
        }
    }

    // "case/AD-2026-004211" (a lease or claim holder) or "AD-2026-004211" (a Jira link); PRs have no case ID.
    private static string? CaseIdOf(string reference)
    {
        string id = reference.StartsWith("case/", StringComparison.Ordinal) ? reference["case/".Length..] : reference;
        return Identifiers.IsCaseId(id) ? id : null;
    }

    private static CiConclusion ConclusionOf(CiRun run) => run.Status != "completed" ? CiConclusion.Pending : run.Conclusion switch
    {
        "success" => CiConclusion.Success,
        "failure" => CiConclusion.Failure,
        "cancelled" => CiConclusion.Cancelled,
        "timed_out" => CiConclusion.TimedOut,
        "action_required" => CiConclusion.ActionRequired,
        "neutral" => CiConclusion.Neutral,
        "skipped" => CiConclusion.Skipped,
        _ => CiConclusion.Stale,
    };

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static List<string> Steps(CiJob job) => job.FailedSteps.Take(20).Select(s => Fence("ci-step", Id(job.Id), s, 200)).ToList();

    private static void AddIfOverlap(List<OverlapItem> items, OverlapKind kind, string reference, IReadOnlyList<string> theirs, IReadOnlyList<string> planned)
    {
        IReadOnlyList<string> shared = PathScope.Overlap(planned, theirs);
        if (shared.Count > 0) items.Add(new OverlapItem(kind, reference, shared));
    }

    private static ReviewComments Rejected(string reason) => new(false, reason, null, null, []);

    // One entry of intake.duplicate_candidates: the reference, where it came from and the fenced text.
    private sealed record CandidateText(string Ref, string Source, double? Score, IReadOnlyList<string>? SharedPaths, string Text);
}
