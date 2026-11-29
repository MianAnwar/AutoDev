using Temporalio.Exceptions;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>Turns a classified failure into the Temporal failure the activity throws (spec Sections 10.3 and 11.4).</summary>
public static class ClaudeFailures
{
    /// <summary>The floor of the next retry delay after a rate limit.</summary>
    public static readonly TimeSpan MinRateLimitDelay = TimeSpan.FromSeconds(30);

    /// <summary>The failure for <paramref name="failure"/>. Messages carry type names only.</summary>
    public static ApplicationFailureException ToApplicationFailure(LlmCallException failure) => failure.Kind switch
    {
        LlmFailureKind.SpendLimit => new ApplicationFailureException("Spend limit reached", errorType: failure.ErrorType, nonRetryable: true),
        LlmFailureKind.RateLimited => new ApplicationFailureException("Rate limited", errorType: failure.ErrorType,
            nextRetryDelay: NextRetryDelay(failure.RetryAfter)),
        LlmFailureKind.BadRequest => new ApplicationFailureException("Bad request", errorType: failure.ErrorType, nonRetryable: true),
        LlmFailureKind.ClientError => new ApplicationFailureException($"Client error: {failure.ErrorType}", errorType: failure.ErrorType, nonRetryable: true),
        _ => new ApplicationFailureException($"Transient model error: {failure.ErrorType}", errorType: failure.ErrorType),
    };

    /// <summary>max(retry-after, 30 s).</summary>
    public static TimeSpan NextRetryDelay(TimeSpan? retryAfter) =>
        retryAfter is { } wait && wait > MinRateLimitDelay ? wait : MinRateLimitDelay;
}
