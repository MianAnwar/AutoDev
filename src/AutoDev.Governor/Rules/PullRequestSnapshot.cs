namespace AutoDev.Governor.Rules;

/// <summary>A changed file; <paramref name="Status"/> is GitHub's (<c>added</c>, <c>modified</c>, <c>removed</c>, <c>renamed</c>, ...).</summary>
public sealed record ChangedFile(string Path, string Status, string? PreviousPath = null);

/// <summary>A review; <paramref name="State"/> is GitHub's (<c>APPROVED</c>, <c>CHANGES_REQUESTED</c>, <c>COMMENTED</c>, <c>DISMISSED</c>).</summary>
public sealed record ReviewFact(string Login, string State, string? CommitId, DateTimeOffset SubmittedAt);

/// <summary>A commit: its author login and whether its message carries an <c>AutoDev-Case:</c> trailer.</summary>
public sealed record CommitFact(string Sha, string? AuthorLogin, bool HasAutoDevTrailer);

/// <summary>A check run on the head SHA; <paramref name="Conclusion"/> is null while it runs.</summary>
public sealed record CheckFact(string Name, string? Conclusion);

/// <summary>Everything the Governor rules read about one PR, fetched once per evaluation.</summary>
public sealed record PullRequestSnapshot(
    string Repo,
    int Number,
    string HeadSha,
    string HeadRef,
    string AuthorLogin,
    IReadOnlyList<ChangedFile> Files,
    IReadOnlyList<ReviewFact> Reviews,
    IReadOnlyList<CommitFact> Commits,
    IReadOnlyList<CheckFact> Checks);
