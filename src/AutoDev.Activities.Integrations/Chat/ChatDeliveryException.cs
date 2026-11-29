namespace AutoDev.Activities.Integrations.Chat;

/// <summary>A chat write failed; <see cref="ErrorType"/> is one of the Section 10.6 chat error types, or a retryable code.</summary>
public sealed class ChatDeliveryException(string errorType, bool retryable, TimeSpan? retryAfter = null, Exception? inner = null)
    : Exception(errorType, inner)
{
    /// <summary>The error type, for example <c>ChannelArchived</c>.</summary>
    public string ErrorType { get; } = errorType;

    /// <summary>False for the non-retryable chat types.</summary>
    public bool Retryable { get; } = retryable;

    /// <summary>The platform's retry-after hint, when rate limited.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
