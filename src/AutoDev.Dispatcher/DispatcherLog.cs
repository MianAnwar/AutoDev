using System.Diagnostics.Metrics;
using AutoDev.Edge.Security;
using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Dispatcher;

/// <summary>Dispatcher logs and metrics: source, reason codes and counts only; no keys, IDs of people or text.</summary>
internal static partial class DispatcherLog
{
    /// <summary><c>autodev.inbox.relayed{channel, outcome}</c>.</summary>
    public static readonly Counter<long> RelayedRows = AutoDevTelemetry.Meter.CreateCounter<long>("autodev.inbox.relayed", "{row}", "Inbox rows relayed");

    /// <summary><c>autodev.inbox.parked{channel}</c>: rows that failed 10 times (alerted, spec Section 10.5).</summary>
    public static readonly Counter<long> Parked = AutoDevTelemetry.Meter.CreateCounter<long>("autodev.inbox.parked", "{row}", "Inbox rows parked");

    /// <summary><c>autodev.inbox.lag</c>: receipt to relay; the dispatcher HPA signal (spec Section 10.1).</summary>
    public static readonly Histogram<double> Lag = AutoDevTelemetry.Meter.CreateHistogram<double>("autodev.inbox.lag", "s", "Inbox relay lag");

    [LoggerMessage(EventId = EdgeLogEvents.RowDispatched, EventName = "dispatcher.relayed", Level = LogLevel.Information,
        Message = "Relayed a {Source} inbox row ({Outcome})")]
    public static partial void Relayed(ILogger logger, string source, string outcome);

    [LoggerMessage(EventId = EdgeLogEvents.RowDropped, EventName = "dispatcher.dropped", Level = LogLevel.Information,
        Message = "Dropped a {Source} inbox row: {Code}")]
    public static partial void Dropped(ILogger logger, string source, string code);

    [LoggerMessage(EventId = EdgeLogEvents.RowFailed, EventName = "dispatcher.failed", Level = LogLevel.Warning,
        Message = "Relaying a {Source} inbox row failed ({ErrorCode}); attempt {Attempt}")]
    public static partial void Failed(ILogger logger, string source, string errorCode, int attempt);

    [LoggerMessage(EventId = EdgeLogEvents.RowParked, EventName = "dispatcher.parked", Level = LogLevel.Error,
        Message = "Parked a {Source} inbox row after repeated failures ({ErrorCode})")]
    public static partial void ParkedRow(ILogger logger, string source, string errorCode);

    [LoggerMessage(EventId = EdgeLogEvents.RelayBackoff, EventName = "dispatcher.backoff", Level = LogLevel.Warning,
        Message = "Inbox relay backing off: {Reason} ({ErrorCode})")]
    public static partial void Backoff(ILogger logger, string reason, string errorCode);

    [LoggerMessage(EventId = EdgeLogEvents.OutboxPublished, EventName = "dispatcher.outbox_published", Level = LogLevel.Information,
        Message = "Published {Count} outbox messages")]
    public static partial void OutboxPublished(ILogger logger, int count);
}
