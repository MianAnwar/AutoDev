using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Policy.Activities;

/// <summary>Policy log events (6000s). Fields are metadata only: codes, counts, tiers and versions.</summary>
internal static partial class PolicyLog
{
    [LoggerMessage(EventId = LogEvents.Policy.ChangesetRejected, EventName = LogEventNames.ChangesetRejected, Level = LogLevel.Warning,
        Message = "Changeset rejected for case {CaseId} at stage {Stage} with {ViolationCount} violations ({Codes})")]
    public static partial void ChangesetRejected(ILogger logger, string caseId, string stage, int violationCount, string codes);

    [LoggerMessage(EventId = LogEvents.Policy.Routing, EventName = LogEventNames.PolicyRouting, Level = LogLevel.Information,
        Message = "Routing for case {CaseId}: inScope={InScope} reason={Reason} autonomy={Autonomy} policy {PolicyVersion}")]
    public static partial void Routed(ILogger logger, string caseId, bool inScope, string? reason, string autonomy, string policyVersion);

    [LoggerMessage(EventId = LogEvents.Policy.Risk, EventName = LogEventNames.PolicyRisk, Level = LogLevel.Information,
        Message = "Risk for case {CaseId} subject {Subject}: tier {Tier}, scope violation {ScopeViolation}, policy {PolicyVersion}")]
    public static partial void RiskDecided(ILogger logger, string caseId, string subject, string tier, bool scopeViolation, string policyVersion);

    [LoggerMessage(EventId = LogEvents.Policy.ComponentRejected, EventName = LogEventNames.PolicyComponentRejected, Level = LogLevel.Warning,
        Message = "Routing for case {CaseId}: the brief's component is not in the service catalog and was ignored, policy {PolicyVersion}")]
    public static partial void ComponentRejected(ILogger logger, string caseId, string policyVersion);

    [LoggerMessage(EventId = LogEvents.Policy.GateSnapshot, EventName = LogEventNames.PolicyGateSnapshot, Level = LogLevel.Information,
        Message = "Gate {GateId} snapshot: kind {Kind}, quorum {Quorum}, {EligibleCount} eligible, policy {PolicyVersion}")]
    public static partial void GateSnapshotted(ILogger logger, string gateId, string kind, int quorum, int eligibleCount, string policyVersion);
}
