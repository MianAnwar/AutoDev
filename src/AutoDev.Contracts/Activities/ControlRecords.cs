using System.Text.Json.Serialization;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;

// Request and response records of IControlActivities: kill switches, trusted keys, budgets and guardrail trips
// (spec Sections 4.6, 8.7, 10.3 and 10.10).
namespace AutoDev.Contracts.Activities;

/// <summary>One engaged kill switch.</summary>
public sealed record KillSwitchState(string Id, PauseLevel Level, KillSwitchScope Scope, string ReasonCode, DateTimeOffset EngagedAt, string? CommandId = null);

/// <summary>The tenant daily budget state (Section 10.10).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TenantBudgetState>))]
public enum TenantBudgetState
{
    Normal,
    /// <summary>At 90%: intake drops to triage-only.</summary>
    TriageOnly,
    /// <summary>At 100%: the gateway denies lanes P2 and P3; cases park as BudgetPaused.</summary>
    AgentsPaused,
    /// <summary>At 110%: P0 and P1 stop too.</summary>
    Exhausted,
}

/// <summary>Input of <c>GetControlState</c>: the scopes that apply to this case.</summary>
public sealed record ControlStateRequest(string Tenant, RepoId? Repo = null, string? ChannelKey = null, string? AgentVersion = null);

/// <summary>
/// Result of <c>GetControlState</c>: re-checked after waking and before implementing (Section 4.6). When App
/// Configuration has been unreachable for over 5 min, <see cref="FlagsStale"/> is set and K2 counts as engaged.
/// </summary>
public sealed record ControlState(
    IReadOnlyList<KillSwitchState> Engaged,
    string PolicyVersion,
    ArtifactRef ConfigSnapshot,
    bool LlmBreakerOpen,
    TenantBudgetState TenantBudget,
    bool FlagsStale,
    DateTimeOffset AsOf)
{
    /// <summary>True when a switch at <paramref name="level"/> or above applies (stale flags count as K2).</summary>
    public bool IsEngaged(PauseLevel level) => Engaged.Any(k => k.Level >= level) || (FlagsStale && level <= PauseLevel.K2);
}

/// <summary>Input of <c>GetTrustedKeys</c>: the public keys of the approval signer, dispatcher, lease signer and kill-switch tooling.</summary>
public sealed record TrustedKeysRequest(string Tenant);

/// <summary>Input of <c>GetCaseBudget</c>.</summary>
public sealed record CaseBudgetRequest(string Tenant, string CaseId);

/// <summary>The case budget from the transactional ledger.</summary>
public sealed record CaseBudget(string Tenant, string CaseId, RiskTier? Tier, decimal CapUsd, decimal TierCapUsd, decimal SpentUsd, decimal ReservedUsd)
{
    /// <summary>True when spent plus <paramref name="nextStepEstimateUsd"/> exceeds the cap (Section 10.10).</summary>
    public bool WouldExceed(decimal nextStepEstimateUsd) => SpentUsd + ReservedUsd + nextStepEstimateUsd > CapUsd;
}

/// <summary>Why the case cap changes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BudgetAdjustmentReason>))]
public enum BudgetAdjustmentReason
{
    /// <summary>The plan's tier set the cap (Low $25, Medium $40, High $60).</summary>
    TierAssigned,
    /// <summary>An approved BudgetExtension (up to 2 times the tier cap; EM above that).</summary>
    ExtensionApproved,
}

/// <summary>Input of <c>AdjustCaseBudget</c>; idempotent by <paramref name="EventKey"/> within the case.</summary>
public sealed record CaseBudgetAdjustment(
    string Tenant,
    string CaseId,
    decimal NewCapUsd,
    BudgetAdjustmentReason Reason,
    string EventKey,
    RiskTier? Tier = null,
    string? GateId = null,
    string? ApprovedByOid = null);

/// <summary>Guardrail event types (metric <c>autodev.guardrail.events</c>, Section 7.4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GuardrailEventType>))]
public enum GuardrailEventType
{
    [JsonStringEnumMemberName("phi_in")] PhiIn,
    [JsonStringEnumMemberName("dlp_blocked")] DlpBlocked,
    [JsonStringEnumMemberName("phi_egressed")] PhiEgressed,
    [JsonStringEnumMemberName("secret")] Secret,
    [JsonStringEnumMemberName("injection")] Injection,
    [JsonStringEnumMemberName("injection_suspected")] InjectionSuspected,
    [JsonStringEnumMemberName("protected_path")] ProtectedPath,
    [JsonStringEnumMemberName("test_weakening")] TestWeakening,
    [JsonStringEnumMemberName("assertion_changed")] AssertionChanged,
    [JsonStringEnumMemberName("changeset_rejected")] ChangesetRejected,
    [JsonStringEnumMemberName("scope_drift")] ScopeDrift,
    [JsonStringEnumMemberName("egress_denied")] EgressDenied,
    [JsonStringEnumMemberName("writer_route_denied")] WriterRouteDenied,
}

/// <summary>
/// Input of <c>RecordGuardrailEvent</c>. It counts toward automatic trips (Section 8.7): more than 3 InjectionSuspected
/// or scope-drift events per repo per hour trip K2; more than 5 DLP blocks per tenant per hour trip K2.
/// </summary>
public sealed record GuardrailEventRequest(string Tenant, string CaseId, GuardrailEventType Type, string EventKey, DateTimeOffset At, RepoId? Repo = null, string? ChannelKey = null);

/// <summary>Result of <c>RecordGuardrailEvent</c>.</summary>
public sealed record GuardrailVerdict(bool KillSwitchTripped, PauseLevel? Level = null, KillSwitchScope? Scope = null);
