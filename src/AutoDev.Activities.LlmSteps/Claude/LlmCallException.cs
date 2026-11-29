namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// A classified Claude call failure. The message carries type names only, never response text (spec Section 7.3).
/// </summary>
public sealed class LlmCallException(LlmFailureKind kind, string errorType, TimeSpan? retryAfter, int? statusCode, string? requestId, Exception? inner)
    : Exception($"Claude call failed: {errorType}", inner)
{
    public LlmFailureKind Kind { get; } = kind;

    /// <summary>The Temporal error type the activity throws.</summary>
    public string ErrorType { get; } = errorType;

    /// <summary>The last response's <c>retry-after</c>, when one was sent.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;

    public int? StatusCode { get; } = statusCode;

    /// <summary>The <c>request-id</c> header, for correlation with Anthropic support (metadata, not content).</summary>
    public string? RequestId { get; } = requestId;
}
