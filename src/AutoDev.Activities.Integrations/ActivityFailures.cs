using Temporalio.Activities;
using Temporalio.Exceptions;

namespace AutoDev.Activities.Integrations;

/// <summary>
/// Temporal failures with the spec's exact error types (Section 10.6). Messages carry the type name only, so no request
/// or response text reaches Temporal history or telemetry (Section 7.3). The integrations pool keeps its own copy so it
/// never references the Writer assembly (Section 3.1: the Writer is a separate pool).
/// </summary>
public static class ActivityFailures
{
    /// <summary>A non-retryable failure of <paramref name="errorType"/>.</summary>
    public static ApplicationFailureException NonRetryable(string errorType) => new(errorType, errorType, nonRetryable: true);

    /// <summary>A retryable failure, optionally with the next retry delay (rate limits).</summary>
    public static ApplicationFailureException Retryable(string errorType, TimeSpan? nextRetryDelay = null) =>
        new(errorType, errorType, nonRetryable: false, nextRetryDelay: nextRetryDelay);

    /// <summary>The activity's cancellation token, or none outside an activity (unit tests).</summary>
    public static CancellationToken Token => ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : CancellationToken.None;
}
