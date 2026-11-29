using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Model;
using AutoDev.GitHubApps;
using Octokit;

namespace AutoDev.Activities.GitHubWriter.Api;

/// <summary>
/// <see cref="IGitHubWriteApi"/> on Octokit 14 (spec Section 11.2), through <c>autodev-github-proxy</c>. Octokit
/// exceptions propagate; <see cref="GitHubErrors"/> maps them to Temporal error types in the activity.
/// </summary>
public sealed class OctokitGitHubWriteApi(GitHubClientFactory clients) : IGitHubWriteApi
{
    /// <inheritdoc />
    public async Task<string?> GetBranchHeadAsync(RepoId repo, string branch, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        try
        {
            Reference reference = await client.Git.Reference.Get(repo.Owner, repo.Name, $"heads/{branch}");
            return reference.Object.Sha;
        }
        catch (NotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<GitCommitInfo> GetCommitAsync(RepoId repo, string sha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        Commit commit = await client.Git.Commit.Get(repo.Owner, repo.Name, sha);
        return new GitCommitInfo(commit.Sha, commit.Tree.Sha, commit.Parents.Select(p => p.Sha).ToList());
    }

    /// <inheritdoc />
    public async Task<byte[]?> GetFileAsync(RepoId repo, string path, string commitSha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        try
        {
            // The JSON contents API returns the file base64-encoded (up to 1 MB; ValidateChangeset caps files at 256 KB).
            IReadOnlyList<RepositoryContent> contents = await client.Repository.Content.GetAllContentsByRef(repo.Owner, repo.Name, path, commitSha);
            RepositoryContent? file = contents.FirstOrDefault(c => c.Type.StringValue == "file" && c.Path == path);
            return file is null ? null : Convert.FromBase64String(file.EncodedContent.Replace("\n", "", StringComparison.Ordinal));
        }
        catch (NotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<string> CreateBlobAsync(RepoId repo, byte[] content, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        BlobReference blob = await client.Git.Blob.Create(repo.Owner, repo.Name,
            new NewBlob { Content = Convert.ToBase64String(content), Encoding = EncodingType.Base64 });
        return blob.Sha;
    }

    /// <inheritdoc />
    public async Task<string> CreateTreeAsync(RepoId repo, string baseTreeSha, IReadOnlyList<TreeChange> changes, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        // Deletions need an explicit "sha": null, which Octokit's NewTreeItem omits, so the body is serialized here.
        string body = JsonSerializer.Serialize(new
        {
            base_tree = baseTreeSha,
            tree = changes.Select(c => new { path = c.Path, mode = c.Mode, type = "blob", sha = c.BlobSha }).ToList(),
        });
        IApiResponse<TreeResponse> response = await client.Connection.Post<TreeResponse>(
            new Uri($"repos/{repo.Owner}/{repo.Name}/git/trees", UriKind.Relative), body, "application/vnd.github+json", "application/json",
            new Dictionary<string, string>(), cancellationToken);
        return response.Body.Sha;
    }

    /// <inheritdoc />
    public async Task<string> CreateCommitAsync(RepoId repo, string message, string treeSha, string parentSha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        Commit commit = await client.Git.Commit.Create(repo.Owner, repo.Name, new NewCommit(message, treeSha, parentSha));
        return commit.Sha;
    }

    /// <inheritdoc />
    public async Task<bool> TryCreateBranchAsync(RepoId repo, string branch, string sha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        try
        {
            await client.Git.Reference.Create(repo.Owner, repo.Name, new NewReference($"refs/heads/{branch}", sha));
            return true;
        }
        catch (ApiValidationException e) when (Mentions(e, "already exists"))
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<bool> TryFastForwardBranchAsync(RepoId repo, string branch, string sha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        try
        {
            await client.Git.Reference.Update(repo.Owner, repo.Name, $"heads/{branch}", new ReferenceUpdate(sha, force: false));
            return true;
        }
        catch (ApiValidationException e) when (Mentions(e, "fast forward"))
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<PullRequestInfo?> FindOpenPullRequestAsync(RepoId target, string headOwner, string headBranch, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(target, cancellationToken);
        IReadOnlyList<PullRequest> open = await client.PullRequest.GetAllForRepository(target.Owner, target.Name,
            new PullRequestRequest { State = ItemStateFilter.Open, Head = IdempotencyKeys.ForkHead(headOwner, headBranch) });
        return open.Select(ToInfo).FirstOrDefault(p => string.Equals(p.HeadOwner, headOwner, StringComparison.OrdinalIgnoreCase) && p.HeadRef == headBranch);
    }

    /// <inheritdoc />
    public async Task<PullRequestInfo?> TryCreateDraftPullRequestAsync(RepoId target, string title, string body, string headOwner, string headBranch,
        string baseBranch, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(target, cancellationToken);
        try
        {
            PullRequest created = await client.PullRequest.Create(target.Owner, target.Name,
                new NewPullRequest(title, IdempotencyKeys.ForkHead(headOwner, headBranch), baseBranch) { Body = body, Draft = true, MaintainerCanModify = false });
            return ToInfo(created);
        }
        catch (ApiValidationException e) when (Mentions(e, "already exists"))
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<PullRequestInfo> GetPullRequestAsync(RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        PullRequest pr = await client.PullRequest.Get(repo.Owner, repo.Name, number);
        return ToInfo(pr) with { ETag = client.GetLastApiInfo()?.Etag };
    }

    /// <inheritdoc />
    public async Task UpdatePullRequestAsync(RepoId repo, int number, string title, string body, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        await client.PullRequest.Update(repo.Owner, repo.Name, number, new PullRequestUpdate { Title = title, Body = body });
    }

    /// <inheritdoc />
    public async Task<bool> TryRequestReviewersAsync(RepoId repo, int number, IReadOnlyList<string> logins, IReadOnlyList<string> teamSlugs,
        CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        try
        {
            await client.PullRequest.ReviewRequest.Create(repo.Owner, repo.Name, number, new PullRequestReviewRequest(logins, teamSlugs));
            return true;
        }
        catch (ApiValidationException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<IssueCommentInfo>> ListIssueCommentsAsync(RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        IReadOnlyList<IssueComment> comments = await client.Issue.Comment.GetAllForIssue(repo.Owner, repo.Name, number);
        return comments.Select(c => new IssueCommentInfo(c.Id, c.User?.Login ?? "", c.Body ?? "", c.CreatedAt)).ToList();
    }

    /// <inheritdoc />
    public async Task<long> CreateIssueCommentAsync(RepoId repo, int number, string body, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        IssueComment comment = await client.Issue.Comment.Create(repo.Owner, repo.Name, number, body);
        return comment.Id;
    }

    /// <inheritdoc />
    public async Task AddLabelsAsync(RepoId repo, int number, IReadOnlyList<string> labels, CancellationToken cancellationToken = default)
    {
        if (labels.Count == 0) return;
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        await client.Issue.Labels.AddToIssue(repo.Owner, repo.Name, number, labels.ToArray());
    }

    /// <inheritdoc />
    public async Task<CiStatusInfo?> GetLatestCiAsync(RepoId repo, string sha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await ClientAsync(repo, cancellationToken);
        CheckSuitesResponse suites = await client.Check.Suite.GetAllForReference(repo.Owner, repo.Name, sha);
        CheckSuite? latest = suites.CheckSuites.OrderByDescending(s => s.Id).FirstOrDefault();
        return latest is null ? null : new CiStatusInfo(latest.Id, MapConclusion(latest));
    }

    private Task<IGitHubClient> ClientAsync(RepoId repo, CancellationToken cancellationToken) => clients.ForRepositoryAsync(repo.Owner, repo.Name, cancellationToken);

    private static bool Mentions(ApiValidationException e, string text) =>
        (e.ApiError?.Message?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
        || (e.ApiError?.Errors?.Any(x => x.Message?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false) ?? false);

    private static PullRequestInfo ToInfo(PullRequest pr) => new(
        pr.Number, pr.State.StringValue, pr.Merged, pr.Draft, pr.Head?.Repository?.Owner?.Login ?? pr.Head?.User?.Login ?? "", pr.Head?.Ref ?? "",
        pr.Head?.Sha ?? "", pr.Base?.Sha ?? "", pr.User?.Login ?? "", pr.UpdatedAt);

    private static CiConclusion MapConclusion(CheckSuite suite)
    {
        if (suite.Status.StringValue != "completed") return CiConclusion.Pending;
        return suite.Conclusion?.StringValue switch
        {
            "success" => CiConclusion.Success,
            "failure" => CiConclusion.Failure,
            "cancelled" => CiConclusion.Cancelled,
            "timed_out" => CiConclusion.TimedOut,
            "action_required" => CiConclusion.ActionRequired,
            "neutral" => CiConclusion.Neutral,
            "skipped" => CiConclusion.Skipped,
            "stale" => CiConclusion.Stale,
            _ => CiConclusion.Pending,
        };
    }
}
