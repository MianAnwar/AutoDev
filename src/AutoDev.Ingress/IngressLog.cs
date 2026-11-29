using System.Diagnostics.Metrics;
using AutoDev.Edge.Security;
using AutoDev.Observability;

namespace AutoDev.Ingress;

/// <summary>Ingress logs and metrics: source, outcome and reason codes only, never bodies, text or user IDs.</summary>
internal static partial class IngressLog
{
    /// <summary><c>autodev.ingress.requests{channel, outcome}</c>.</summary>
    public static readonly Counter<long> Requests = AutoDevTelemetry.Meter.CreateCounter<long>("autodev.ingress.requests", "{request}",
        "Inbound requests by source and outcome");

    [LoggerMessage(EventId = LogEvents.Edge.IngressAcked, EventName = LogEventNames.IngressAcked, Level = LogLevel.Information,
        Message = "Ingress persisted a {Source} request")]
    public static partial void Acked(ILogger logger, string source);

    [LoggerMessage(EventId = LogEvents.Edge.IngressRejected, EventName = LogEventNames.IngressRejected, Level = LogLevel.Warning,
        Message = "Ingress rejected a {Source} request: {Reason}")]
    public static partial void Rejected(ILogger logger, string source, string reason);

    [LoggerMessage(EventId = EdgeLogEvents.IngressDuplicate, EventName = "ingress.duplicate", Level = LogLevel.Information,
        Message = "Ingress acknowledged a duplicate {Source} delivery")]
    public static partial void Duplicate(ILogger logger, string source);

    [LoggerMessage(EventId = EdgeLogEvents.IngressDropped, EventName = "ingress.dropped", Level = LogLevel.Information,
        Message = "Ingress dropped a {Source} event: {Reason}")]
    public static partial void Dropped(ILogger logger, string source, string reason);

    [LoggerMessage(EventId = EdgeLogEvents.SignerCallFailed, EventName = "ingress.signer_failed", Level = LogLevel.Warning,
        Message = "The approval signer did not mint a token for a {Source} click: {Reason}")]
    public static partial void SignerRefused(ILogger logger, string source, string reason);

    [LoggerMessage(EventId = EdgeLogEvents.ModalOpenFailed, EventName = "ingress.modal_failed", Level = LogLevel.Warning,
        Message = "Opening the Slack comment modal failed ({ErrorCode})")]
    public static partial void ModalFailed(ILogger logger, string errorCode);

    /// <summary>Counts an outcome (<c>persisted</c>, <c>duplicate</c>, <c>dropped</c>, <c>rejected</c>, ...).</summary>
    public static void Count(string source, string outcome) =>
        Requests.Add(1, new(MetricLabels.Channel, source), new(MetricLabels.Outcome, outcome));
}
