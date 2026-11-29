using System.Text.Json.Serialization;
using AutoDev.Contracts.Activities;

namespace AutoDev.Contracts.Phases;

/// <summary>Variants of <see cref="PlanningOutcome"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PlanningOutcomeKind>))]
public enum PlanningOutcomeKind
{
    /// <summary>The proposal is rendered and DLP-clean; the case opens PlanApproval (or ProposalOnly at L1 or Restricted).</summary>
    ProposalReady,
    /// <summary>A blocking critique remained after one revision: Escalated.</summary>
    BlockingCritique,
    Refused,
    /// <summary>Outbound DLP blocked the proposal: Parked for privacy review.</summary>
    DlpBlocked,
    Incomplete,
}

/// <summary>
/// <c>PlanningOutcome{proposalRef, planSha256, tier, quorum, roles, estimateUsd}</c> (spec Section 4.2). Tier, quorum
/// and roles are in <see cref="Risk"/>.
/// </summary>
public sealed record PlanningOutcome
{
    public required PlanningOutcomeKind Kind { get; init; }

    public required int PlanVersion { get; init; }

    public ArtifactRef? ProposalRef { get; init; }

    /// <summary>The plan digest that approvals bind to (covers the expanded file list).</summary>
    public string? PlanSha256 { get; init; }

    /// <summary>Tier, quorum, roles, step-up, case cap and line cap from <c>EvaluateRiskPolicy</c>.</summary>
    public RiskDecision? Risk { get; init; }

    /// <summary>The pre-flight estimate shown on the card.</summary>
    public decimal EstimateUsd { get; init; }

    public ArtifactRef? OptionsRef { get; init; }

    public ArtifactRef? CritiqueRef { get; init; }

    public string? RecommendedOptionId { get; init; }

    /// <summary>Scope globs expanded at the pinned SHA into an explicit file list.</summary>
    public IReadOnlyList<string> ScopePaths { get; init; } = [];

    public IReadOnlyList<string> NewFiles { get; init; } = [];

    public IReadOnlyList<string> PlannedDependencies { get; init; } = [];

    public string? RefusalCategory { get; init; }

    public IReadOnlyList<ArtifactRef> PartialRefs { get; init; } = [];

    public decimal SpentUsd { get; init; }
}
