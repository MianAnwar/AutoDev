using System.Diagnostics;
using OpenTelemetry;

namespace AutoDev.Observability;

/// <summary>
/// Span hygiene (spec Sections 7.3 and 11.5): clears status descriptions (Temporal's interceptor puts the exception
/// message there) and exception tags set directly on the span. Exception events are read-only once recorded; Temporal and
/// OpenTelemetry record them through <see cref="Activity.AddException"/>, which <see cref="ExceptionTagSanitizer"/>
/// sanitizes at the source. A span whose events still carry exception text is marked unrecorded, so exporters drop it,
/// and the drop is counted. Register before the exporter.
/// </summary>
public sealed class ExceptionScrubbingProcessor : BaseProcessor<Activity>
{
    private static readonly string[] Forbidden = [TelemetryAttributes.ExceptionMessage, TelemetryAttributes.ExceptionStacktrace, "otel.status_description"];

    /// <inheritdoc />
    public override void OnEnd(Activity data)
    {
        if (data.StatusDescription is not null) data.SetStatus(data.Status);
        foreach (string key in Forbidden) data.SetTag(key, null);

        if (!data.Events.Any(e => e.Tags.Any(IsUnscrubbedExceptionText))) return;
        data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
        AutoDevTelemetry.TelemetrySpansDropped.Add(1);
    }

    private static bool IsUnscrubbedExceptionText(KeyValuePair<string, object?> tag) =>
        tag.Key is TelemetryAttributes.ExceptionMessage or TelemetryAttributes.ExceptionStacktrace
        && !Equals(tag.Value, ExceptionTagSanitizer.Scrubbed);
}
