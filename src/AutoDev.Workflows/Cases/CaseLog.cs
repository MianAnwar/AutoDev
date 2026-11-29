using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// Source-generated log messages of the review fixes in the case and gate workflows (event IDs from <see cref="LogEvents"/>,
/// spec Section 7.3). Structured fields only: IDs, states and codes, never text.
/// </summary>
internal static partial class CaseLog
{
    [LoggerMessage(EventId = LogEvents.Workflows.SnapshotStartRefused, EventName = LogEventNames.CaseSnapshotRefused, Level = LogLevel.Warning,
        Message = "Case {CaseId}: a fresh run carried a snapshot; it was ignored")]
    public static partial void SnapshotRefused(this ILogger logger, string caseId);

    [LoggerMessage(EventId = LogEvents.Workflows.StartUnverified, EventName = LogEventNames.CaseStartUnverified, Level = LogLevel.Warning,
        Message = "Case {CaseId}: no verified start message arrived; the case is rejected")]
    public static partial void StartUnverified(this ILogger logger, string caseId);

    [LoggerMessage(EventId = LogEvents.Workflows.OutcomeHeldWhilePaused, EventName = LogEventNames.CaseOutcomeHeld, Level = LogLevel.Warning,
        Message = "Case {CaseId}: {Outcome} landed while {State}; held, the phase re-runs from its inputs")]
    public static partial void OutcomeHeld(this ILogger logger, string caseId, string outcome, string state);

    [LoggerMessage(EventId = LogEvents.Workflows.GateReopened, EventName = LogEventNames.GateReopened, Level = LogLevel.Information,
        Message = "Gate {GateId} reopened ({Kind}) after {From}")]
    public static partial void GateReopened(this ILogger logger, string gateId, string kind, string from);
}
