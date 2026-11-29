using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Activities.Integrations;

/// <summary>Source-generated log events of the integrations pool (range 2000s, spec Section 7.3). Counts and codes only, never text.</summary>
internal static partial class IntegrationsLog
{
    [LoggerMessage(EventId = LogEvents.Integrations.JiraLinked, EventName = LogEventNames.JiraLinked, Level = LogLevel.Information,
        Message = "Jira issue {IssueKey} linked to case {CaseId} (created: {Created})")]
    public static partial void JiraLinked(this ILogger logger, string caseId, string issueKey, bool created);

    [LoggerMessage(EventId = LogEvents.Integrations.RedactionCompleted, EventName = LogEventNames.RedactionCompleted, Level = LogLevel.Information,
        Message = "Redaction completed for case {CaseId}: {EntityCount} entities, {MarkerCount} injection markers")]
    public static partial void RedactionCompleted(this ILogger logger, string caseId, int entityCount, int markerCount);

    [LoggerMessage(EventId = LogEvents.Integrations.RedactionPhiFound, EventName = LogEventNames.RedactionPhiFound, Level = LogLevel.Warning,
        Message = "PHI found for case {CaseId} (quoted block: {InQuotedBlock})")]
    public static partial void RedactionPhiFound(this ILogger logger, string caseId, bool inQuotedBlock);

    [LoggerMessage(EventId = LogEvents.Integrations.InjectionSuspected, EventName = LogEventNames.RedactionInjectionSuspected, Level = LogLevel.Warning,
        Message = "Injection heuristics matched for case {CaseId}: {MarkerCount} markers")]
    public static partial void RedactionInjectionSuspected(this ILogger logger, string caseId, int markerCount);

    [LoggerMessage(EventId = LogEvents.Integrations.DlpBlocked, EventName = LogEventNames.DlpBlocked, Level = LogLevel.Warning,
        Message = "Outbound DLP blocked a {Target} write for case {CaseId}: {FindingTypes}")]
    public static partial void DlpBlocked(this ILogger logger, string caseId, string target, string findingTypes);

    [LoggerMessage(EventId = LogEvents.Integrations.PhiEgressed, EventName = LogEventNames.PhiEgressed, Level = LogLevel.Critical,
        Message = "PHI found after posting for case {CaseId}")]
    public static partial void PhiEgressed(this ILogger logger, string caseId);

    [LoggerMessage(EventId = LogEvents.Integrations.PrivacyTicketOpened, EventName = LogEventNames.PrivacyTicketOpened, Level = LogLevel.Information,
        Message = "Privacy ticket {TicketKey} ({Kind}) for case {CaseId}")]
    public static partial void PrivacyTicketOpened(this ILogger logger, string caseId, string ticketKey, string kind);

    [LoggerMessage(EventId = 2006, EventName = "chat.posted", Level = LogLevel.Debug,
        Message = "Chat {Operation} on {Platform} for case {CaseId} (existing: {AlreadyExisted})")]
    public static partial void ChatPosted(this ILogger logger, string caseId, string platform, string operation, bool alreadyExisted);

    [LoggerMessage(EventId = 2007, EventName = "chat.failed", Level = LogLevel.Warning,
        Message = "Chat {Operation} failed for case {CaseId} with {ErrorType}")]
    public static partial void ChatFailed(this ILogger logger, string caseId, string operation, string errorType);

    [LoggerMessage(EventId = 2008, EventName = "guardrail.tripped", Level = LogLevel.Critical,
        Message = "Guardrail {Type} tripped {Level} on {Scope}")]
    public static partial void GuardrailTripped(this ILogger logger, string type, string level, string scope);

    [LoggerMessage(EventId = 2009, EventName = "repo.lease.requested", Level = LogLevel.Information,
        Message = "Lease {LeaseId} requested from {CoordinatorId}")]
    public static partial void LeaseRequested(this ILogger logger, string leaseId, string coordinatorId);

    [LoggerMessage(EventId = 2010, EventName = "ledger.chain_invalid", Level = LogLevel.Critical,
        Message = "Ledger chain of tenant {Tenant} failed at seq {Seq}: {ReasonCode}")]
    public static partial void LedgerChainInvalid(this ILogger logger, string tenant, long seq, string reasonCode);

    [LoggerMessage(EventId = 2011, EventName = "outbound.phi_sweep", Level = LogLevel.Information,
        Message = "Outbound PHI sweep of tenant {Tenant}: {Scanned} posts re-scanned, {Hits} hits")]
    public static partial void PhiSweepFinished(this ILogger logger, string tenant, int scanned, int hits);
}
