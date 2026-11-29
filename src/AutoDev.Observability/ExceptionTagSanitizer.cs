using System.Diagnostics;

namespace AutoDev.Observability;

/// <summary>
/// Sanitizes exception events at the source (spec Sections 7.3 and 11.5). .NET's <see cref="Activity.AddException"/>
/// stores event tags read-only, so they cannot be scrubbed after the fact; it does, however, skip its own
/// <c>exception.message</c> and <c>exception.stacktrace</c> tags when a listener's <see cref="ActivityListener.ExceptionRecorder"/>
/// already set them. This listener sets both to <see cref="Scrubbed"/> and adds the stable <c>autodev.error_code</c>.
/// It samples nothing itself, so it never changes which spans are recorded.
/// </summary>
public static class ExceptionTagSanitizer
{
    /// <summary>The value that replaces exception messages and stack traces.</summary>
    public const string Scrubbed = "[scrubbed]";

    private static readonly Lock Gate = new();
    private static ActivityListener? _shared;

    /// <summary>Registers the process-wide sanitizer once.</summary>
    public static void EnsureRegistered()
    {
        lock (Gate) _shared ??= Register();
    }

    /// <summary>Registers a sanitizer listener; dispose it to remove it.</summary>
    public static ActivityListener Register()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.None,
            ExceptionRecorder = Sanitize,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static void Sanitize(Activity activity, Exception exception, ref TagList tags)
    {
        tags.Add(TelemetryAttributes.ExceptionMessage, Scrubbed);
        tags.Add(TelemetryAttributes.ExceptionStacktrace, Scrubbed);
        tags.Add(TelemetryAttributes.ErrorCode, ErrorCodes.For(exception));
    }
}
