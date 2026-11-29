// Plain records of the read-only GitHub client used on autodev.integrations.
namespace AutoDev.Activities.Integrations.GitHub;

/// <summary>A conversation or review comment as re-read by ID (spec Section 8.5).</summary>
/// <param name="Path">The file of a review comment; null for conversation comments.</param>
public sealed record GitHubComment(long Id, string AuthorLogin, string Body, DateTimeOffset CreatedAt, string? Path = null);

/// <summary>An open PR and the files it touches.</summary>
public sealed record OpenPullRequest(int Number, string HeadOwner, string HeadRef, IReadOnlyList<string> Files);

/// <summary>A GitHub Actions run as re-read by ID (spec Section 2.3 row 30). Status and conclusion are GitHub's values.</summary>
public sealed record CiRun(long Id, string HeadSha, string Status, string? Conclusion);

/// <summary>One job of a CI run, with the names of its failed steps.</summary>
public sealed record CiJob(long Id, string Name, string? Conclusion, IReadOnlyList<string> FailedSteps);
