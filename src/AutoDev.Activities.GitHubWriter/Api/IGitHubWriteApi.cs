using AutoDev.Contracts;

namespace AutoDev.Activities.GitHubWriter.Api;

/// <summary>
/// The GitHub surface the Writer may use, shaped like the <c>autodev-github-proxy</c> allowlist (spec Sections 3.1 and
/// 8.6): Git Data blobs, trees and commits; refs under <c>refs/heads/autodev/</c> (create and fast-forward only); draft
/// PRs; title and body PATCH; reviewer requests; issue comments and labels; reads. There is deliberately no force, no
/// ref delete, no merge and no ready-for-review.
/// </summary>
public interface IGitHubWriteApi
{
    /// <summary>The SHA a branch points at, or null when it does not exist.</summary>
    Task<string?> GetBranchHeadAsync(RepoId repo, string branch, CancellationToken cancellationToken = default);

    /// <summary>A commit's tree and parents.</summary>
    Task<GitCommitInfo> GetCommitAsync(RepoId repo, string sha, CancellationToken cancellationToken = default);

    /// <summary>A file's bytes at <paramref name="commitSha"/>, or null when the path does not exist there.</summary>
    Task<byte[]?> GetFileAsync(RepoId repo, string path, string commitSha, CancellationToken cancellationToken = default);

    /// <summary>Creates a blob and returns its SHA.</summary>
    Task<string> CreateBlobAsync(RepoId repo, byte[] content, CancellationToken cancellationToken = default);

    /// <summary>Creates a tree from <paramref name="baseTreeSha"/> plus <paramref name="changes"/> and returns its SHA.</summary>
    Task<string> CreateTreeAsync(RepoId repo, string baseTreeSha, IReadOnlyList<TreeChange> changes, CancellationToken cancellationToken = default);

    /// <summary>Creates a commit with no custom author, committer or signature, so GitHub signs it (Section 8.6).</summary>
    Task<string> CreateCommitAsync(RepoId repo, string message, string treeSha, string parentSha, CancellationToken cancellationToken = default);

    /// <summary>Creates <c>refs/heads/{branch}</c> at <paramref name="sha"/>; false when the branch already exists.</summary>
    Task<bool> TryCreateBranchAsync(RepoId repo, string branch, string sha, CancellationToken cancellationToken = default);

    /// <summary>Moves the branch to <paramref name="sha"/> as a fast-forward; false when GitHub refuses a non-fast-forward. Never forces.</summary>
    Task<bool> TryFastForwardBranchAsync(RepoId repo, string branch, string sha, CancellationToken cancellationToken = default);

    /// <summary>The open PR whose head is <c>{owner}:{branch}</c>, if any.</summary>
    Task<PullRequestInfo?> FindOpenPullRequestAsync(RepoId target, string headOwner, string headBranch, CancellationToken cancellationToken = default);

    /// <summary>Opens a draft PR; null when GitHub answers 422 "already exists".</summary>
    Task<PullRequestInfo?> TryCreateDraftPullRequestAsync(RepoId target, string title, string body, string headOwner, string headBranch,
        string baseBranch, CancellationToken cancellationToken = default);

    /// <summary>Reads a PR (the ETag of the response is returned).</summary>
    Task<PullRequestInfo> GetPullRequestAsync(RepoId repo, int number, CancellationToken cancellationToken = default);

    /// <summary>PATCHes title and body only.</summary>
    Task UpdatePullRequestAsync(RepoId repo, int number, string title, string body, CancellationToken cancellationToken = default);

    /// <summary>Requests reviewers; false when GitHub answers 422 (for example a user who is not a collaborator).</summary>
    Task<bool> TryRequestReviewersAsync(RepoId repo, int number, IReadOnlyList<string> logins, IReadOnlyList<string> teamSlugs,
        CancellationToken cancellationToken = default);

    /// <summary>Every conversation comment on the PR.</summary>
    Task<IReadOnlyList<IssueCommentInfo>> ListIssueCommentsAsync(RepoId repo, int number, CancellationToken cancellationToken = default);

    /// <summary>Posts a conversation comment and returns its ID.</summary>
    Task<long> CreateIssueCommentAsync(RepoId repo, int number, string body, CancellationToken cancellationToken = default);

    /// <summary>Adds labels (existing ones are kept; adding one again is a no-op).</summary>
    Task AddLabelsAsync(RepoId repo, int number, IReadOnlyList<string> labels, CancellationToken cancellationToken = default);

    /// <summary>The latest check suite on <paramref name="sha"/>, if any.</summary>
    Task<CiStatusInfo?> GetLatestCiAsync(RepoId repo, string sha, CancellationToken cancellationToken = default);
}
