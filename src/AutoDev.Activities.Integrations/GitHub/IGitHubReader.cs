using AutoDev.Contracts;

namespace AutoDev.Activities.Integrations.GitHub;

/// <summary>
/// Read-only GitHub access for the integrations pool (spec Sections 4.6, 6.1 and 8.5): drift checks, comment re-reads,
/// CODEOWNERS and open PRs. It uses its own read-only App; the Writer's key never reaches this pool.
/// </summary>
public interface IGitHubReader
{
    /// <summary>The SHA a branch points at.</summary>
    Task<string> GetBranchHeadAsync(RepoId repo, string branch, CancellationToken cancellationToken = default);

    /// <summary>The paths changed between two commits.</summary>
    Task<IReadOnlyList<string>> CompareFilesAsync(RepoId repo, string baseSha, string headSha, CancellationToken cancellationToken = default);

    /// <summary>A conversation comment by ID, or null when it does not exist.</summary>
    Task<GitHubComment?> GetIssueCommentAsync(RepoId repo, long commentId, CancellationToken cancellationToken = default);

    /// <summary>The review comments of a PR.</summary>
    Task<IReadOnlyList<GitHubComment>> ListReviewCommentsAsync(RepoId repo, int number, CancellationToken cancellationToken = default);

    /// <summary>The files a PR touches.</summary>
    Task<IReadOnlyList<string>> ListPullRequestFilesAsync(RepoId repo, int number, CancellationToken cancellationToken = default);

    /// <summary>
    /// The CODEOWNERS text at <paramref name="sha"/> (<c>.github/</c>, root or <c>docs/</c>; the default branch head when
    /// null), or null when the repo has none.
    /// </summary>
    Task<string?> GetCodeOwnersAsync(RepoId repo, string? sha, CancellationToken cancellationToken = default);

    /// <summary>The logins of the active members of <c>@{org}/{teamSlug}</c>, child teams included.</summary>
    Task<IReadOnlyList<string>> ListTeamMembersAsync(string org, string teamSlug, CancellationToken cancellationToken = default);

    /// <summary>Every file path of the tree at <paramref name="sha"/> (blobs only), for scope glob expansion (Section 5.2).</summary>
    Task<IReadOnlyList<string>> ListFilesAsync(RepoId repo, string sha, CancellationToken cancellationToken = default);

    /// <summary>A GitHub Actions run, or null when it does not exist.</summary>
    Task<CiRun?> GetCiRunAsync(RepoId repo, long runId, CancellationToken cancellationToken = default);

    /// <summary>The jobs of a run.</summary>
    Task<IReadOnlyList<CiJob>> ListCiJobsAsync(RepoId repo, long runId, CancellationToken cancellationToken = default);

    /// <summary>A job's plain-text log, or null when it has expired or does not exist.</summary>
    Task<string?> GetCiJobLogAsync(RepoId repo, long jobId, CancellationToken cancellationToken = default);

    /// <summary>True when <paramref name="login"/> is an active member of <c>@{org}/{teamSlug}</c>.</summary>
    Task<bool> IsTeamMemberAsync(string org, string teamSlug, string login, CancellationToken cancellationToken = default);

    /// <summary>Up to <paramref name="max"/> open PRs with their files.</summary>
    Task<IReadOnlyList<OpenPullRequest>> ListOpenPullRequestsAsync(RepoId repo, int max, CancellationToken cancellationToken = default);
}
