using System.Text.Json;

namespace AutoDev.LlmGateway.Proxy;

/// <summary>
/// Classifies an upstream 429 for logging and metrics (spec Sections 9.3 and 10.3). The response always passes through
/// unchanged, so workers apply the same spend-limit rule: the error code first, else no <c>retry-after</c>.
/// </summary>
public static class UpstreamClassifier
{
    /// <summary>True when the 429 is a spend limit rather than a rate limit.</summary>
    public static bool IsSpendLimit(string body, bool hasRetryAfter)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out JsonElement error) && error.TryGetProperty("details", out JsonElement details) &&
                details.TryGetProperty("error_code", out JsonElement code) && code.GetString() is { } value)
                return value.EndsWith("spend_limit_reached", StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            // Unreadable body: fall back to the header rule.
        }
        return !hasRetryAfter;
    }
}
