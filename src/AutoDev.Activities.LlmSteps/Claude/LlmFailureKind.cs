namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>How a failed Claude call is handled (spec Sections 5.4, 10.3 and 11.6).</summary>
public enum LlmFailureKind
{
    /// <summary>Spend-limit 429: non-retryable <c>SpendLimit</c>; the case parks and on-call is paged.</summary>
    SpendLimit,
    /// <summary>Ordinary 429 after the SDK's retries: retryable <c>RateLimited</c> after max(retry-after, 30 s).</summary>
    RateLimited,
    /// <summary>400: non-retryable <c>BadRequest</c> (includes features a HIPAA-ready organization rejects).</summary>
    BadRequest,
    /// <summary>401, 403, 404, 413, 422 and other 4xx: non-retryable, error type is the exception class name.</summary>
    ClientError,
    /// <summary>5xx, 529 and network errors: retryable.</summary>
    Transient,
}
