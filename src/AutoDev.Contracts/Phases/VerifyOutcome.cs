using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Phases;

/// <summary>Variants of <see cref="VerifyOutcome"/> (spec Section 4.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VerifyOutcomeKind>))]
public enum VerifyOutcomeKind
{
    Pass,
    Fail,
    /// <summary>Paths outside scope, a recomputed tier above the approved tier, or a diff over the tier's line cap.</summary>
    ScopeViolation,
    Incomplete,
}

/// <summary>
/// <c>VerifyOutcome{Pass or Fail(reasons) or ScopeViolation(paths, recomputedTier, diffLines) or Incomplete; reportRef,
/// findingsRef}</c>. Test failures are results, not errors.
/// </summary>
public sealed record VerifyOutcome
{
    public required VerifyOutcomeKind Kind { get; init; }

    public ArtifactRef? ReportRef { get; init; }

    public ArtifactRef? FindingsRef { get; init; }

    /// <summary>Fail: stable codes, for example <c>build_failed</c>, <c>tests_failed</c>, <c>review_blocking</c>, <c>changeset_rejected</c>.</summary>
    public IReadOnlyList<string> FailReasons { get; init; } = [];

    public IReadOnlyList<string> OutOfScopePaths { get; init; } = [];

    public RiskTier? RecomputedTier { get; init; }

    public int DiffLines { get; init; }

    public IReadOnlyList<ArtifactRef> PartialRefs { get; init; } = [];

    public decimal SpentUsd { get; init; }
}
