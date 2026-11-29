namespace AutoDev.Policy.Changesets;

/// <summary>What the exact changeset is validated against (spec Section 5.3): the approved plan's explicit scope.</summary>
public sealed record ChangesetFacts(
    string Repo,
    IReadOnlyList<string> ApprovedScope,
    IReadOnlyList<string> NewFiles,
    IReadOnlyList<string> PlannedDependencies,
    IReadOnlyList<string> AllowedModeChanges);
