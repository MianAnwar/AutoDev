using System.Globalization;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// Captures the <c>retry-after</c> header of the last response of a call (spec Sections 10.3 and 11.4).
/// VERIFY(spec §11.4): Anthropic 13.12.0 exposes <c>ErrorCode</c>, <c>RequestID</c> and <c>WorkspaceID</c> on
/// <c>AnthropicApiException</c> but no header accessor, so this handler sits in <c>ClientOptions.Handlers</c> and
/// records the header per call through an async-local scope. Re-check when upgrading the SDK.
/// </summary>
public sealed class ResponseHeaderCapture : DelegatingHandler
{
    private static readonly AsyncLocal<Scope?> Current = new();

    /// <summary>Starts capturing for the calls made in the current async flow.</summary>
    public static Scope Begin() => Current.Value = new Scope();

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
        Current.Value?.Record(response);
        return response;
    }

    /// <summary>What the last response of a call carried.</summary>
    public sealed class Scope
    {
        /// <summary>The <c>retry-after</c> (or <c>retry-after-ms</c>) of the last response; null when absent.</summary>
        public TimeSpan? RetryAfter { get; private set; }

        internal void Record(HttpResponseMessage response) => RetryAfter = Parse(response);

        /// <summary>Parses <c>retry-after-ms</c>, then <c>retry-after</c> seconds or an HTTP date.</summary>
        public static TimeSpan? Parse(HttpResponseMessage response)
        {
            if (response.Headers.TryGetValues("retry-after-ms", out IEnumerable<string>? ms) &&
                double.TryParse(ms.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double millis) && millis >= 0)
                return TimeSpan.FromMilliseconds(millis);
            if (response.Headers.RetryAfter is { } header)
            {
                if (header.Delta is { } delta) return delta;
                // An HTTP-date is measured against the response's own Date header, so no local clock is involved.
                if (header.Date is { } date && response.Headers.Date is { } sent) return date > sent ? date - sent : TimeSpan.Zero;
            }
            return null;
        }
    }
}
