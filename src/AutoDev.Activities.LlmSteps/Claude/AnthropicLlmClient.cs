using Anthropic;
using Anthropic.Core;
using Anthropic.Models.Messages;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// The production <see cref="ILlmClient"/> on the official Anthropic SDK 13.12.0 (spec Sections 5.1, 7.7 and 11.4).
/// Each call gets the opaque conversation ID, the gateway lane headers and, for non-streaming steps, a per-request
/// timeout. Streams are aggregated with the SDK's <c>Aggregate()</c> (13.12.0 ships a non-beta aggregator, so the
/// spec's AutoDev <c>MessageAccumulator</c> is not needed). SDK exceptions become <see cref="LlmCallException"/>.
/// </summary>
public sealed class AnthropicLlmClient(IAnthropicClient client) : ILlmClient
{
    /// <summary>Header carrying the gateway lane.</summary>
    public const string LaneHeader = "x-autodev-lane";

    /// <summary>Header carrying the case ID for P2 fair share (a case ID, never PHI).</summary>
    public const string CaseHeader = "x-autodev-case-id";

    /// <summary>A non-secret placeholder: the gateway strips client credentials and injects the workspace key.</summary>
    public const string GatewayCredentialPlaceholder = "injected-by-autodev-llm-gateway";

    /// <inheritdoc />
    public async Task<Message> CreateMessageAsync(MessageCreateParams request, LlmCallOptions options, CancellationToken cancellationToken)
    {
        IAnthropicClient call = client.WithOptions(o => o with
        {
            OpenTelemetryRequest = new OpenTelemetryRequestOptions { ConversationId = options.ConversationId },
            Timeout = !options.Stream && options.Timeout is { } timeout ? timeout : o.Timeout,
            ExtraHeaders = WithLane(o.ExtraHeaders, options),
        });
        ResponseHeaderCapture.Scope capture = ResponseHeaderCapture.Begin();
        try
        {
            return options.Stream
                ? await call.Messages.CreateStreaming(request, cancellationToken).Aggregate()
                : await call.Messages.Create(request, cancellationToken);
        }
        catch (Exception ex) when (ClaudeErrorMapper.Map(ex, capture.RetryAfter) is { } mapped)
        {
            throw mapped;
        }
    }

    /// <summary>
    /// The SDK client: metadata-only telemetry set in code (so <c>ANTHROPIC_OPEN_TELEMETRY*</c> variables are ignored),
    /// the retry-after capture handler, and the gateway base URL when configured.
    /// </summary>
    // VERIFY(spec §9.1): Workload Identity Federation for the HIPAA-ready organization; until then the gateway injects
    // per-workspace API keys from Key Vault and workers hold no credential.
    public static AnthropicClient CreateSdkClient(LlmOptions options, HttpClient? httpClient = null) => new(new ClientOptions
    {
        BaseUrl = options.GatewayUrl?.ToString().TrimEnd('/') ?? "https://api.anthropic.com",
        ApiKey = options.GatewayUrl is null ? null : GatewayCredentialPlaceholder,
        MaxRetries = options.MaxRetries,
        HttpClient = httpClient ?? new HttpClient(),
        Handlers = [new ResponseHeaderCapture()],
        OpenTelemetry = new OpenTelemetryOptions { Traces = new OpenTelemetryTraces { ContentMode = OpenTelemetryContentMode.MetadataOnly } },
    });

    private static Dictionary<string, string> WithLane(IReadOnlyDictionary<string, string>? existing, LlmCallOptions options)
    {
        var headers = existing is null ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : new Dictionary<string, string>(existing, StringComparer.OrdinalIgnoreCase);
        headers[LaneHeader] = options.Lane.ToString();
        headers[CaseHeader] = options.CaseId;
        return headers;
    }
}
