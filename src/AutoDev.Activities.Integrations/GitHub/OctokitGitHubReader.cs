using System.Text;
using AutoDev.Contracts;
using AutoDev.GitHubApps;
using Octokit;

namespace AutoDev.Activities.Integrations.GitHub;

/// <summary><see cref="IGitHubReader"/> on Octokit 14 with a read-only App installation token (spec Section 11.2).</summary>
public sealed class OctokitGitHubReader(GitHubClientFactory clients) : IGitHubReader
{
    private static readonly string[] CodeOwnersPaths = [".github/CODEOWNERS", "CODEOWNERS", "docs/CODEOWNERS"];

    /// <inheritdoc />
    public async Task<string> GetBranchHeadAsync(RepoId repo, string branch, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        return (await client.Git.Reference.Get(repo.Owner, repo.Name, $"heads/{branch}")).Object.Sha;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> CompareFilesAsync(RepoId repo, string baseSha, string headSha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        CompareResult compare = await client.Repository.Commit.Compare(repo.Owner, repo.Name, baseSha, headSha);
        // TODO(spec §4.6): compare lists at most 300 files; beyond that, page the commits and union their files.
        return compare.Files.SelectMany(f => f.PreviousFileName is { Length: > 0 } previous ? new[] { f.Filename, previous } : [f.Filename]).Distinct().ToList();
    }

    /// <inheritdoc />
    public async Task<GitHubComment?> GetIssueCommentAsync(RepoId repo, long commentId, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        try
        {
            IssueComment c = await client.Issue.Comment.Get(repo.Owner, repo.Name, commentId);
            return new GitHubComment(c.Id, c.User?.Login ?? "", c.Body ?? "", c.CreatedAt);
        }
        catch (NotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GitHubComment>> ListReviewCommentsAsync(RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        IReadOnlyList<PullRequestReviewComment> comments = await client.PullRequest.ReviewComment.GetAll(repo.Owner, repo.Name, number);
        return comments.Select(c => new GitHubComment(c.Id, c.User?.Login ?? "", c.Body ?? "", c.CreatedAt, c.Path)).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListPullRequestFilesAsync(RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        return (await client.PullRequest.Files(repo.Owner, repo.Name, number)).Select(f => f.FileName).ToList();
    }

    /// <inheritdoc />
    public async Task<string?> GetCodeOwnersAsync(RepoId repo, string? sha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        foreach (string path in CodeOwnersPaths)
        {
            try
            {
                byte[] raw = sha is null
                    ? await client.Repository.Content.GetRawContent(repo.Owner, repo.Name, path)
                    : await client.Repository.Content.GetRawContentByRef(repo.Owner, repo.Name, path, sha);
                return Encoding.UTF8.GetString(raw);
            }
            catch (NotFoundException)
            {
            }
        }
        return null;
    }

    /// <inheritdoc />
    public async Task<bool> IsTeamMemberAsync(string org, string teamSlug, string login, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await clients.ForRepositoryAsync(org, ".github", cancellationToken);
        try
        {
            // GET /orgs/{org}/teams/{slug}/memberships/{username}; 404 means not a member.
            IApiResponse<Dictionary<string, object>> response = await client.Connection.Get<Dictionary<string, object>>(
                new Uri($"orgs/{org}/teams/{teamSlug}/memberships/{login}", UriKind.Relative), new Dictionary<string, string>());
            return response.Body.TryGetValue("state", out object? state) && state?.ToString() == "active";
        }
        catch (NotFoundException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListTeamMembersAsync(string org, string teamSlug, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await clients.ForRepositoryAsync(org, ".github", cancellationToken);
        // GET /orgs/{org}/teams/{slug}/members lists active members, child teams included.
        IReadOnlyList<User> members = await new ApiConnection(client.Connection).GetAll<User>(
            new Uri($"orgs/{org}/teams/{teamSlug}/members", UriKind.Relative), new Dictionary<string, string> { ["role"] = "all" });
        return members.Select(m => m.Login).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListFilesAsync(RepoId repo, string sha, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        TreeResponse tree = await client.Git.Tree.GetRecursive(repo.Owner, repo.Name, sha);
        // TODO(spec §5.2): a truncated tree (over 100,000 entries) needs a walk by subtree; it fails closed until then.
        if (tree.Truncated) throw new NotSupportedException("TODO(spec §5.2): the recursive tree was truncated");
        return tree.Tree.Where(i => i.Type.Value == TreeType.Blob).Select(i => i.Path).ToList();
    }

    /// <inheritdoc />
    public async Task<CiRun?> GetCiRunAsync(RepoId repo, long runId, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        try
        {
            WorkflowRun run = await client.Actions.Workflows.Runs.Get(repo.Owner, repo.Name, runId);
            return new CiRun(run.Id, run.HeadSha, run.Status.StringValue, run.Conclusion?.StringValue);
        }
        catch (NotFoundException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CiJob>> ListCiJobsAsync(RepoId repo, long runId, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        WorkflowJobsResponse jobs = await client.Actions.Workflows.Jobs.List(repo.Owner, repo.Name, runId);
        return jobs.Jobs.Select(j => new CiJob(j.Id, j.Name, j.Conclusion?.StringValue,
            (j.Steps ?? []).Where(s => s.Conclusion?.StringValue == "failure").Select(s => s.Name).ToList())).ToList();
    }

    /// <inheritdoc />
    public async Task<string?> GetCiJobLogAsync(RepoId repo, long jobId, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        try
        {
            return await client.Actions.Workflows.Jobs.GetLogs(repo.Owner, repo.Name, jobId);
        }
        catch (Exception e) when (e is NotFoundException || (e is ApiException api && api.StatusCode == System.Net.HttpStatusCode.Gone))
        {
            return null;   // logs expire after the repo's retention period
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OpenPullRequest>> ListOpenPullRequestsAsync(RepoId repo, int max, CancellationToken cancellationToken = default)
    {
        IGitHubClient client = await Client(repo, cancellationToken);
        IReadOnlyList<PullRequest> open = await client.PullRequest.GetAllForRepository(repo.Owner, repo.Name,
            new PullRequestRequest { State = ItemStateFilter.Open }, new ApiOptions { PageSize = max, PageCount = 1 });
        var result = new List<OpenPullRequest>();
        foreach (PullRequest pr in open.Take(max))
        {
            IReadOnlyList<PullRequestFile> files = await client.PullRequest.Files(repo.Owner, repo.Name, pr.Number);
            result.Add(new OpenPullRequest(pr.Number, pr.Head?.Repository?.Owner?.Login ?? "", pr.Head?.Ref ?? "", files.Select(f => f.FileName).ToList()));
        }
        return result;
    }

    private Task<IGitHubClient> Client(RepoId repo, CancellationToken ct) => clients.ForRepositoryAsync(repo.Owner, repo.Name, ct);
}
