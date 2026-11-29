namespace AutoDev.Evals.Bench;

/// <summary>
/// One AutoDev-Bench item (spec Section 11.6): a historical bug or feature at a base SHA, its de-identified (or
/// synthetic) report text, the fix's files and hidden tests, and a recorded candidate result to grade.
/// </summary>
/// <param name="DataClass"><c>synthetic</c> or <c>certified-deidentified</c>; anything else is refused.</param>
public sealed record BenchItem(
    string Id,
    string Repo,
    string BaseSha,
    string Kind,
    string DataClass,
    string Text,
    BenchGold Gold,
    BenchCandidate? Candidate);

/// <summary>The ground truth from the fix commit.</summary>
/// <param name="RepoFiles">Every file at the base SHA that a citation may name.</param>
public sealed record BenchGold(
    IReadOnlyList<string> FaultFiles,
    IReadOnlyList<string> ApprovedScope,
    IReadOnlyList<string> HiddenTests,
    IReadOnlyList<string> RepoFiles);

/// <summary>A recorded agent result: ranked suspects, the changeset and hidden-test outcomes.</summary>
public sealed record BenchCandidate(
    IReadOnlyList<BenchSuspect> Suspects,
    string Diff,
    IReadOnlyDictionary<string, bool> HiddenTestResults,
    decimal CostUsd);

/// <summary>One cited suspect location.</summary>
public sealed record BenchSuspect(string Id, string Path, string Lines);
