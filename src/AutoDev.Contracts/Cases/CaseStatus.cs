using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>GetStatus</c> query result (spec Section 4.2), read by the portal and the dispatcher. Metadata only. Members
/// are init-only with defaults so G1 can add members additively; only G1 may change this file after phase 1.
/// </summary>
public sealed record CaseStatus
{
    public required string CaseId { get; init; }

    public required string Tenant { get; init; }

    public required CaseStateName State { get; init; }

    public CaseStateName? PriorState { get; init; }

    public DateTimeOffset StateEnteredAt { get; init; }

    public CaseKind? Kind { get; init; }

    public InvestigationMode? Mode { get; init; }

    public RiskTier? Tier { get; init; }

    public AutonomyLevel? Autonomy { get; init; }

    public bool SecuritySensitive { get; init; }

    public ParkReason? ParkReason { get; init; }

    public PauseLevel? PauseLevel { get; init; }

    /// <summary>The open gate's workflow ID, if any.</summary>
    public string? OpenGateId { get; init; }

    public GateKind? OpenGateKind { get; init; }

    public PrRef? Pr { get; init; }

    public string? JiraKey { get; init; }

    public int PlanVersion { get; init; }

    public int ImplementAttempt { get; init; }

    public decimal SpentUsd { get; init; }

    public decimal CaseCapUsd { get; init; }

    public bool NotificationDebt { get; init; }

    // G1 additions (additive).

    /// <summary>A repo write lease is held.</summary>
    public bool LeaseHeld { get; init; }

    /// <summary>Registered messages not yet consumed.</summary>
    public int PendingMessages { get; init; }

    public int ClarificationRound { get; init; }

    public int RevisionRound { get; init; }

    /// <summary>The attempt label of the current or last phase run, for example <c>a2</c> or <c>v1</c>.</summary>
    public string? AttemptLabel { get; init; }
}
