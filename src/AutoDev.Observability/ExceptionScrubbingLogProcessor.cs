using OpenTelemetry;
using OpenTelemetry.Logs;

namespace AutoDev.Observability;

/// <summary>
/// Log hygiene (spec Sections 7.3 and 11.5): copies the exception type and a stable error code into attributes and
/// clears the exception from the record before export. The full exception belongs in a restricted <c>error.detail</c>
/// artifact, referenced by <c>error.detailRef</c>. Register before the exporter.
/// </summary>
public sealed class ExceptionScrubbingLogProcessor : BaseProcessor<LogRecord>
{
    /// <inheritdoc />
    public override void OnEnd(LogRecord data)
    {
        if (data.Exception is not { } exception) return;
        var attributes = data.Attributes?.ToList() ?? [];
        attributes.Add(new(TelemetryAttributes.ExceptionType, exception.GetType().FullName));
        attributes.Add(new(TelemetryAttributes.ErrorCode, ErrorCodes.For(exception)));
        data.Attributes = attributes;
        data.Exception = null;
    }
}
