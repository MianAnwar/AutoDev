using Anthropic.Exceptions;
using AutoDev.Contracts;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// Classifies Anthropic SDK exceptions (spec Sections 5.4, 10.3 and 11.6), most specific first:
/// <list type="number">
/// <item>429 (<see cref="AnthropicRateLimitException"/>): a spend limit when the typed exception or
/// <c>error.details.error_code</c> says so (Anthropic 13.12.0 exposes both); with no readable code, a 429 without
/// <c>retry-after</c> counts as a spend limit; otherwise a rate limit.</item>
/// <item>400: <c>BadRequest</c>. Other 4xx: the 401, 403, 404, 413 and 422 class names (non-retryable).</item>
/// <item>5xx, 529, stream errors and network errors: retryable.</item>
/// </list>
/// </summary>
public static class ClaudeErrorMapper
{
    /// <summary>The <c>error.details.error_code</c> of a spend cap.</summary>
    public const string EnforcedSpendLimitCode = "enforced_spend_limit_reached";

    /// <summary>Maps an SDK exception; null when <paramref name="exception"/> is not an Anthropic failure.</summary>
    /// <param name="retryAfter">The last response's <c>retry-after</c>, captured by <see cref="ResponseHeaderCapture"/>.</param>
    public static LlmCallException? Map(Exception exception, TimeSpan? retryAfter)
    {
        switch (exception)
        {
            case AnthropicRateLimitException rate:
                bool spend = IsSpendLimitCode(rate.ErrorCode) || (rate.ErrorCode is null && retryAfter is null);
                return spend
                    ? new LlmCallException(LlmFailureKind.SpendLimit, ErrorTypes.SpendLimit, null, 429, rate.RequestID, rate)
                    : new LlmCallException(LlmFailureKind.RateLimited, ErrorTypes.RateLimited, retryAfter, 429, rate.RequestID, rate);
            case AnthropicBadRequestException bad:
                return new LlmCallException(LlmFailureKind.BadRequest, ErrorTypes.BadRequest, null, 400, bad.RequestID, bad);
            case Anthropic4xxException client:
                // A linked-organization spend limit arrives as 402; it is a spend limit too.
                if (IsSpendLimitCode(client.ErrorCode))
                    return new LlmCallException(LlmFailureKind.SpendLimit, ErrorTypes.SpendLimit, null, (int)client.StatusCode, client.RequestID, client);
                return new LlmCallException(LlmFailureKind.ClientError, ClientErrorType(client), null, (int)client.StatusCode, client.RequestID, client);
            case AnthropicApiException api:
                return new LlmCallException(LlmFailureKind.Transient, api.GetType().Name, retryAfter, (int)api.StatusCode, api.RequestID, api);
            case AnthropicSseException or AnthropicIOException:
                return new LlmCallException(LlmFailureKind.Transient, exception.GetType().Name, null, null, null, exception);
            default:
                return null;
        }
    }

    private static bool IsSpendLimitCode(string? code) =>
        code is not null && (code == EnforcedSpendLimitCode || code.EndsWith("spend_limit_reached", StringComparison.Ordinal));

    // The spec's error types are the base status classes, even when the SDK throws a code-specific subclass.
    private static string ClientErrorType(Anthropic4xxException client) => (int)client.StatusCode switch
    {
        401 => ErrorTypes.AnthropicUnauthorized,
        403 => ErrorTypes.AnthropicForbidden,
        404 => ErrorTypes.AnthropicNotFound,
        413 => ErrorTypes.AnthropicContentTooLarge,
        422 => ErrorTypes.AnthropicUnprocessableEntity,
        _ => client.GetType().Name,
    };
}
