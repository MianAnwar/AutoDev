using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Phases;

/// <summary>Variants of <see cref="InvestigationOutcome"/> (spec Section 4.2).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InvestigationOutcomeKind>))]
public enum InvestigationOutcomeKind
{
    Diagnosed,
    ImpactAnalyzed,
    NotLocalized,
    BudgetExhausted,
    Refused,
    InjectionSuspected,
    Incomplete,
}

/// <summary>
/// <c>InvestigationOutcome{Diagnosed or ImpactAnalyzed or NotLocalized or BudgetExhausted or Refused or
/// InjectionSuspected or Incomplete; refs}</c>. In shadow mode (L0) any variant ends the case Observed.
/// </summary>
public sealed record InvestigationOutcome
{
    public required InvestigationOutcomeKind Kind { get; init; }

    public required InvestigationMode Mode { get; init; }

    public RepoPin? Repo { get; init; }

    public ArtifactRef? RepoMapRef { get; init; }

    /// <summary><c>investigation.report</c> (bug) or <c>impact.analysis</c> (feature).</summary>
    public ArtifactRef? ReportRef { get; init; }

    public ArtifactRef? ValidationRef { get; init; }

    public ArtifactRef? ReproPatchRef { get; init; }

    public ArtifactRef? ReproResultRef { get; init; }

    public ReproStatus Repro { get; init; } = ReproStatus.NotAttempted;

    public ArtifactRef? DiagnosisRef { get; init; }

    public double? Confidence { get; init; }

    /// <summary>Refused: the model's <c>StopDetails.Category</c>, shown on the Escalation gate.</summary>
    public string? RefusalCategory { get; init; }

    public IReadOnlyList<ArtifactRef> PartialRefs { get; init; } = [];

    public decimal SpentUsd { get; init; }
}
