using AutoDev.Contracts.Model;

// Plain records exchanged with IGitHubWriteApi, so activities never depend on Octokit types (spec Section 8.6).
namespace AutoDev.Activities.GitHubWriter.Api;

/// <summary>A git commit: its SHA, tree and parents.</summary>
public sealed record GitCommitInfo(string Sha, string TreeSha, IReadOnlyList<string> Parents);

/// <summary>One tree change on top of a base tree: a new blob at <paramref name="Path"/>, or a deletion when <paramref name="BlobSha"/> is null.</summary>
public sealed record TreeChange(string Path, string Mode, string? BlobSha);

/// <summary>A pull request as read from GitHub.</summary>
public sealed record PullRequestInfo(
    int Number,
    string State,
    bool Merged,
    bool Draft,
    string HeadOwner,
    string HeadRef,
    string HeadSha,
    string BaseSha,
    string AuthorLogin,
    DateTimeOffset UpdatedAt,
    string? ETag = null);

/// <summary>An issue or PR conversation comment.</summary>
public sealed record IssueCommentInfo(long Id, string AuthorLogin, string Body, DateTimeOffset CreatedAt);

/// <summary>The latest CI result on a commit (check suites; the Writer has Checks read only).</summary>
public sealed record CiStatusInfo(long SuiteId, CiConclusion Conclusion);
