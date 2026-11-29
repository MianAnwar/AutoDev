using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Workflows;

/// <summary>
/// Source-generated log messages of the spine (event IDs from <see cref="LogEvents"/>, names from <see cref="LogEventNames"/>,
/// spec Section 7.3). Workflows log through <c>Workflow.Logger</c>, which suppresses output during replay. Structured
/// fields only: IDs, states and codes, never text.
/// </summary>
internal static partial class WorkflowLog
{
    [LoggerMessage(EventId = LogEvents.Shared.SecurityEventDropped, Level = LogLevel.Warning, Message = "Dropped {Message}: {Check}")]
    public static partial void SecurityEventDropped(this ILogger logger, string message, string check);

    [LoggerMessage(EventId = LogEvents.Workflows.CaseStarted, EventName = LogEventNames.CaseStarted, Level = LogLevel.Information,
        Message = "Case {CaseId} started")]
    public static partial void CaseStarted(this ILogger logger, string caseId);

    [LoggerMessage(EventId = LogEvents.Workflows.CaseTransition, EventName = LogEventNames.CaseTransition, Level = LogLevel.Information,
        Message = "Case {CaseId}: {From} -> {To} ({Trigger})")]
    public static partial void CaseMoved(this ILogger logger, string caseId, string from, string to, string trigger);

    [LoggerMessage(EventId = LogEvents.Workflows.CaseReplan, EventName = LogEventNames.CaseReplan, Level = LogLevel.Information,
        Message = "Case {CaseId} re-plans ({Trigger})")]
    public static partial void CaseReplan(this ILogger logger, string caseId, string trigger);

    [LoggerMessage(EventId = LogEvents.Workflows.CaseEscalated, EventName = LogEventNames.CaseEscalated, Level = LogLevel.Information,
        Message = "Case {CaseId} escalated from {From} ({Trigger})")]
    public static partial void CaseEscalated(this ILogger logger, string caseId, string from, string trigger);

    [LoggerMessage(EventId = LogEvents.Workflows.CaseParked, EventName = LogEventNames.CaseParked, Level = LogLevel.Warning,
        Message = "Case {CaseId} parked in {From} ({Trigger})")]
    public static partial void CaseParked(this ILogger logger, string caseId, string from, string trigger);

    [LoggerMessage(EventId = LogEvents.Workflows.CasePaused, EventName = LogEventNames.CasePaused, Level = LogLevel.Warning,
        Message = "Case {CaseId} paused in {From} ({Trigger})")]
    public static partial void CasePaused(this ILogger logger, string caseId, string from, string trigger);

    [LoggerMessage(EventId = LogEvents.Workflows.CaseResumed, EventName = LogEventNames.CaseResumed, Level = LogLevel.Information,
        Message = "Case {CaseId} resumed into {To} ({Trigger})")]
    public static partial void CaseResumed(this ILogger logger, string caseId, string to, string trigger);

    [LoggerMessage(EventId = LogEvents.Workflows.CaseHandedOff, EventName = LogEventNames.CaseHandedOff, Level = LogLevel.Information,
        Message = "Case {CaseId} handed off ({Trigger})")]
    public static partial void CaseHandedOff(this ILogger logger, string caseId, string trigger);

    [LoggerMessage(EventId = LogEvents.Workflows.CaseClosed, EventName = LogEventNames.CaseClosed, Level = LogLevel.Information,
        Message = "Case {CaseId} closed as {Terminal} ({Trigger})")]
    public static partial void CaseClosed(this ILogger logger, string caseId, string terminal, string trigger);

    [LoggerMessage(EventId = LogEvents.Workflows.GateOpened, EventName = LogEventNames.GateOpened, Level = LogLevel.Information,
        Message = "Gate {GateId} opened ({Kind})")]
    public static partial void GateOpened(this ILogger logger, string gateId, string kind);

    [LoggerMessage(EventId = LogEvents.Workflows.GateDecisionRejected, EventName = LogEventNames.GateDecisionRejected, Level = LogLevel.Warning,
        Message = "Rejected {Update}: {Reason}")]
    public static partial void UpdateRejected(this ILogger logger, string update, string reason);

    [LoggerMessage(EventId = LogEvents.Workflows.RepoLeaseQueued, EventName = LogEventNames.RepoLeaseQueued, Level = LogLevel.Information,
        Message = "Lease {LeaseId} requested")]
    public static partial void LeaseRequested(this ILogger logger, string leaseId);

    [LoggerMessage(EventId = LogEvents.Workflows.RepoLeaseReleased, EventName = LogEventNames.RepoLeaseReleased, Level = LogLevel.Warning,
        Message = "Release of {Resource} failed ({ErrorType}); the coordinator TTL or the sandbox expiry frees it")]
    public static partial void ReleaseFailed(this ILogger logger, string resource, string errorType);

    [LoggerMessage(EventId = LogEvents.Workflows.WorkflowContinuedAsNew, EventName = LogEventNames.WorkflowContinuedAsNew,
        Level = LogLevel.Information, Message = "Case {CaseId} continues as new in {State}")]
    public static partial void ContinuedAsNew(this ILogger logger, string caseId, string state);

    [LoggerMessage(EventId = LogEvents.Workflows.NotificationDebt, EventName = LogEventNames.CaseNotificationDebt, Level = LogLevel.Warning,
        Message = "Notification {Action} failed ({ErrorType}); notification debt recorded")]
    public static partial void NotificationDebt(this ILogger logger, string action, string errorType);
}
