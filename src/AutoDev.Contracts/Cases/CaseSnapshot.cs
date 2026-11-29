using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// Case state carried across continue-as-new (spec Sections 4.2 and 4.8). Versioned with an upcaster. Members are
/// init-only with defaults so G1 can add members additively; only G1 may change this file after phase 1.
/// </summary>
public sealed record CaseSnapshot
{
    /// <summary>
    /// The version this assembly writes. Schema 2 added <see cref="StartVerified"/>; <see cref="Upcast"/> lifts schema 1.
    /// </summary>
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public required CaseStateName State { get; init; }

    /// <summary>The state remembered under the Paused or Parked overlay.</summary>
    public CaseStateName? PriorState { get; init; }

    public DateTimeOffset StateEnteredAt { get; init; }

    public CaseKind? Kind { get; init; }

    public InvestigationMode? Mode { get; init; }

    public bool SecuritySensitive { get; init; }

    public AutonomyLevel? Autonomy { get; init; }

    /// <summary>The tier of the current plan.</summary>
    public RiskTier? Tier { get; init; }

    /// <summary>The tier the approval covers; CI repairs and revisions stay within it.</summary>
    public RiskTier? ApprovedTier { get; init; }

    public RoutingDecision? Routing { get; init; }

    public RepoPin? Repo { get; init; }

    /// <summary>The approved scope: the expanded file list.</summary>
    public IReadOnlyList<string> ScopePaths { get; init; } = [];

    public IReadOnlyList<string> NewFiles { get; init; } = [];

    public int PlanVersion { get; init; }

    public string? PlanSha256 { get; init; }

    public string? ApprovedOptionId { get; init; }

    /// <summary>When G1 approved; approval validity is 7 days (Low, Medium) or 3 days (High).</summary>
    public DateTimeOffset? ApprovedAt { get; init; }

    public IReadOnlyList<string> ApproverOids { get; init; } = [];

    /// <summary>The latest artifact per type (keyed by artifact type name).</summary>
    public IReadOnlyDictionary<string, ArtifactRef> LatestArtifacts { get; init; } = new Dictionary<string, ArtifactRef>();

    /// <summary>The last attempt number per phase slug.</summary>
    public IReadOnlyDictionary<string, int> PhaseAttempts { get; init; } = new Dictionary<string, int>();

    public CaseCounters Counters { get; init; } = new();

    public PrRef? Pr { get; init; }

    public string? PrHeadSha { get; init; }

    public DateTimeOffset? PrOpenedAt { get; init; }

    public DateTimeOffset? LastPrActivityAt { get; init; }

    /// <summary>A soft path claim is held on the coordinator until the PR closes.</summary>
    public bool HasSoftClaim { get; init; }

    public JiraLink? Jira { get; init; }

    public ChatMessageRef? CaseCard { get; init; }

    public decimal CaseCapUsd { get; init; }

    public decimal SpentUsd { get; init; }

    public ParkReason? ParkReason { get; init; }

    /// <summary>The failing error type behind <see cref="ParkReason"/> (type name only, never a message).</summary>
    public string? ParkErrorType { get; init; }

    public DateTimeOffset? ParkedAt { get; init; }

    public PauseLevel? PauseLevel { get; init; }

    /// <summary>The accepted <c>PauseCommand.CommandId</c>; resume assertions are bound to it.</summary>
    public string? PauseCommandId { get; init; }

    /// <summary>Messages registered but not yet consumed (inbox refs only).</summary>
    public IReadOnlyList<InboundMessage> PendingMessages { get; init; } = [];

    public TrustedKeys? TrustedKeys { get; init; }

    public bool NotificationDebt { get; init; }

    public ArtifactRef? ConfigSnapshot { get; init; }

    public string? PolicyVersion { get; init; }

    // G1 additions (additive, schema 1): everything the spine needs to resume at a quiescent boundary.

    /// <summary>The content-safety screen flagged injection: tier +1 for any re-plan; approvers acknowledge the quarantine.</summary>
    public bool InjectionFlagged { get; init; }

    /// <summary>New dependencies the approved plan lists.</summary>
    public IReadOnlyList<string> PlannedDependencies { get; init; } = [];

    /// <summary>The risk decision of the current plan (tier, quorum, roles, caps).</summary>
    public RiskDecision? Risk { get; init; }

    /// <summary>The tier cap before any BudgetExtension.</summary>
    public decimal TierCapUsd { get; init; }

    /// <summary>The pre-flight estimate of the current plan.</summary>
    public decimal EstimateUsd { get; init; }

    /// <summary>The option the planner recommended.</summary>
    public string? RecommendedOptionId { get; init; }

    /// <summary>How long the approval stays valid (7 days Low and Medium, 3 days High).</summary>
    public TimeSpan ApprovalValidity { get; init; }

    /// <summary>Re-runs of Investigation after NotLocalized or BudgetExhausted (bound 1).</summary>
    public int InvestigationRetries { get; init; }

    /// <summary>The <c>.r{m}</c> infrastructure re-run counter per phase slug for the current attempt.</summary>
    public IReadOnlyDictionary<string, int> InfraReruns { get; init; } = new Dictionary<string, int>();

    /// <summary>Implement attempts started under the current approval or revision round (the loop bound).</summary>
    public int BoundAttempts { get; init; }

    /// <summary><c>CheckBaseDrift</c> must run before the case enters <see cref="DriftCheckFor"/>.</summary>
    public bool NeedsDriftCheck { get; init; }

    /// <summary>The state the pending drift check guards (AwaitingRepoLease after G1, Implementing, Publishing).</summary>
    public CaseStateName? DriftCheckFor { get; init; }

    /// <summary>A head mismatch re-implements on the current head instead of re-planning.</summary>
    public bool RepinOnly { get; init; }

    /// <summary>The state a granted lease leads to (Implementing, Verifying, Publishing or Revising).</summary>
    public CaseStateName? LeaseTarget { get; init; }

    /// <summary>The lease ID requested from the coordinator and not yet granted.</summary>
    public string? LeaseRequestedId { get; init; }

    public DateTimeOffset? LeaseRequestedAt { get; init; }

    /// <summary>Lease requests so far; lease IDs are <c>{caseId}:{n}</c>.</summary>
    public int LeaseRequests { get; init; }

    /// <summary>The granted lease (null at every quiescent boundary).</summary>
    public RepoLease? Lease { get; init; }

    /// <summary>A sandbox may exist for the case; released on entering any wait.</summary>
    public bool HasSandbox { get; init; }

    /// <summary>Revising runs Implement, then Verify, then Publish.</summary>
    public PhaseKind? RevisionStep { get; init; }

    /// <summary>The state an Escalated case came from (GrantAttempts only from Implementing or Verifying).</summary>
    public CaseStateName? EscalatedFrom { get; init; }

    /// <summary>A stable reason code for the escalation package.</summary>
    public string? EscalationReason { get; init; }

    /// <summary>Paths a ScopeChange gate asks to add to the approved scope.</summary>
    public IReadOnlyList<string> RequestedScopePaths { get; init; } = [];

    public string? ScopeChangeReason { get; init; }

    /// <summary>The tier recomputed for a scope delta, when verification reported it.</summary>
    public RiskTier? RecomputedTier { get; init; }

    /// <summary>Feedback for the next implementation attempt (verify report, review findings, revision request).</summary>
    public IReadOnlyList<ArtifactRef> Feedback { get; init; } = [];

    /// <summary>Screened human guidance or a gate comment for the next phase run (after <c>IngestHumanText</c>).</summary>
    public ArtifactRef? GuidanceRef { get; init; }

    /// <summary>The first message and every clarification answer, as inbox refs (never text).</summary>
    public IReadOnlyList<InboxRef> IntakeMessages { get; init; } = [];

    /// <summary>Recently registered inbox IDs, so a redelivery after continue-as-new is not processed twice.</summary>
    public IReadOnlyList<string> SeenInboxIds { get; init; } = [];

    /// <summary>Everyone who may cancel or take over: requester, case owner and the eligible approvers of the last gate.</summary>
    public IReadOnlyList<string> EligibleOids { get; init; } = [];

    /// <summary>What the BudgetExtension gate shows.</summary>
    public BudgetRequestInfo? PendingBudget { get; init; }

    public long? LastCiRunId { get; init; }

    /// <summary>The run for which a CI re-run was requested from the case owner.</summary>
    public long? CiRerunRunId { get; init; }

    public DateTimeOffset? CiRerunRequestedAt { get; init; }

    public bool CiRerunOverdueNotified { get; init; }

    /// <summary>PR nudges sent (2 and 7 business days).</summary>
    public int PrNudgesSent { get; init; }

    /// <summary>A PR or CI webhook hint arrived since the last <c>FetchPrState</c>.</summary>
    public bool PrHint { get; init; }

    /// <summary>A <c>/autodev revise</c> comment to re-read by ID.</summary>
    public long? ReviseCommentId { get; init; }

    public string? ReviseRequestedBy { get; init; }

    /// <summary>The last unsigned <c>Nudge</c> reason not yet handled (a hint only).</summary>
    public NudgeReason? PendingNudge { get; init; }

    /// <summary>A jittered automatic resume from Parked is due at this time.</summary>
    public DateTimeOffset? AutoResumeAt { get; init; }

    public bool ParkedOverdueNotified { get; init; }

    /// <summary>The state a BudgetExtension or ScopeChange wait returns to once approved.</summary>
    public CaseStateName? ResumeTo { get; init; }

    /// <summary>The business calendar of the last gate snapshot; PR nudges and CI follow-ups use it.</summary>
    public BusinessCalendar? Calendar { get; init; }

    // Review fixes (schema 2).

    /// <summary>
    /// The case's first message arrived as a verified <c>RegisterMessage</c> (signed envelope checked), so the case may
    /// leave Received (review finding SEC-1). A fresh run starts false; continue-as-new carries it.
    /// </summary>
    public bool StartVerified { get; init; }

    /// <summary>
    /// Returns this snapshot at <see cref="CurrentSchemaVersion"/>; throws for a version newer than this assembly or older
    /// than schema 1. Schema 1 becomes schema 2 with <see cref="StartVerified"/> true: schema 1 snapshots only ever came
    /// from continue-as-new of running cases, which had passed the start checks. The workflow must honour a snapshot only
    /// after continue-as-new and ignore one on a fresh start, so this cannot be used to skip verification.
    /// </summary>
    public CaseSnapshot Upcast() => SchemaVersion switch
    {
        CurrentSchemaVersion => this,
        > CurrentSchemaVersion => throw new NotSupportedException($"Snapshot schema {SchemaVersion} is newer than {CurrentSchemaVersion}"),
        1 => this with { SchemaVersion = CurrentSchemaVersion, StartVerified = true },
        _ => throw new NotSupportedException($"No upcaster from snapshot schema {SchemaVersion}"),
    };
}
