using AutoDev.Contracts;

namespace AutoDev.Activities.Integrations.GitHub;

/// <summary>An in-memory <see cref="IGitHubReader"/> for Local mode and tests; tests set its state directly.</summary>
public sealed class FakeGitHubReader : IGitHubReader
{
    /// <summary>Branch heads by <c>owner/name:branch</c>.</summary>
    public Dictionary<string, string> Heads { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Changed files by <c>base..head</c>.</summary>
    public Dictionary<string, IReadOnlyList<string>> Comparisons { get; } = new(StringComparer.Ordinal);

    /// <summary>Conversation comments by ID.</summary>
    public Dictionary<long, GitHubComment> IssueComments { get; } = [];

    /// <summary>Review comments by PR number.</summary>
    public Dictionary<int, List<GitHubComment>> ReviewComments { get; } = [];

    /// <summary>Files by PR number.</summary>
    public Dictionary<int, IReadOnlyList<string>> PullRequestFiles { get; } = [];

    /// <summary>The CODEOWNERS text, if any.</summary>
    public string? CodeOwners { get; set; }

    /// <summary>Team members as <c>org/team:login</c>.</summary>
    public HashSet<string> TeamMembers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Open PRs.</summary>
    public List<OpenPullRequest> OpenPullRequests { get; } = [];

    /// <summary>File paths by commit SHA.</summary>
    public Dictionary<string, IReadOnlyList<string>> Trees { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>CI runs by ID.</summary>
    public Dictionary<long, CiRun> CiRuns { get; } = [];

    /// <summary>CI jobs by run ID.</summary>
    public Dictionary<long, IReadOnlyList<CiJob>> CiJobs { get; } = [];

    /// <summary>Job logs by job ID (absent means expired).</summary>
    public Dictionary<long, string> CiJobLogs { get; } = [];

    /// <inheritdoc />
    public Task<string> GetBranchHeadAsync(RepoId repo, string branch, CancellationToken cancellationToken = default) =>
        Task.FromResult(Heads[$"{repo.FullName()}:{branch}"]);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> CompareFilesAsync(RepoId repo, string baseSha, string headSha, CancellationToken cancellationToken = default) =>
        Task.FromResult(Comparisons.TryGetValue($"{baseSha}..{headSha}", out var files) ? files : []);

    /// <inheritdoc />
    public Task<GitHubComment?> GetIssueCommentAsync(RepoId repo, long commentId, CancellationToken cancellationToken = default) =>
        Task.FromResult(IssueComments.GetValueOrDefault(commentId));

    /// <inheritdoc />
    public Task<IReadOnlyList<GitHubComment>> ListReviewCommentsAsync(RepoId repo, int number, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<GitHubComment>>(ReviewComments.TryGetValue(number, out var list) ? list : []);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ListPullRequestFilesAsync(RepoId repo, int number, CancellationToken cancellationToken = default) =>
        Task.FromResult(PullRequestFiles.TryGetValue(number, out var files) ? files : []);

    /// <inheritdoc />
    public Task<string?> GetCodeOwnersAsync(RepoId repo, string? sha, CancellationToken cancellationToken = default) => Task.FromResult(CodeOwners);

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ListTeamMembersAsync(string org, string teamSlug, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>(TeamMembers.Where(m => m.StartsWith($"{org}/{teamSlug}:", StringComparison.OrdinalIgnoreCase))
            .Select(m => m[(m.IndexOf(':', StringComparison.Ordinal) + 1)..]).ToList());

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ListFilesAsync(RepoId repo, string sha, CancellationToken cancellationToken = default) =>
        Task.FromResult(Trees.TryGetValue(sha, out var files) ? files : []);

    /// <inheritdoc />
    public Task<CiRun?> GetCiRunAsync(RepoId repo, long runId, CancellationToken cancellationToken = default) => Task.FromResult(CiRuns.GetValueOrDefault(runId));

    /// <inheritdoc />
    public Task<IReadOnlyList<CiJob>> ListCiJobsAsync(RepoId repo, long runId, CancellationToken cancellationToken = default) =>
        Task.FromResult(CiJobs.TryGetValue(runId, out var jobs) ? jobs : []);

    /// <inheritdoc />
    public Task<string?> GetCiJobLogAsync(RepoId repo, long jobId, CancellationToken cancellationToken = default) => Task.FromResult(CiJobLogs.GetValueOrDefault(jobId));

    /// <inheritdoc />
    public Task<bool> IsTeamMemberAsync(string org, string teamSlug, string login, CancellationToken cancellationToken = default) =>
        Task.FromResult(TeamMembers.Contains($"{org}/{teamSlug}:{login}"));

    /// <inheritdoc />
    public Task<IReadOnlyList<OpenPullRequest>> ListOpenPullRequestsAsync(RepoId repo, int max, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OpenPullRequest>>(OpenPullRequests.Take(max).ToList());
}
