using AutoDev.Contracts.Temporal;
using AutoDev.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Temporalio.Client;

namespace AutoDev.Edge.Security.Temporal;

/// <summary>Temporal client settings of the edge (<c>AutoDev:Temporal</c>, spec Sections 3.1 and 11.5).</summary>
public sealed class TemporalClientSettings
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Temporal";

    public string Address { get; set; } = "localhost:7233";

    /// <summary>One namespace per tenant and environment.</summary>
    public string Namespace { get; set; } = "default";

    /// <summary>Temporal Cloud API key (Key Vault in production).</summary>
    public string? ApiKey { get; set; }

    /// <summary>Use TLS (always with Temporal Cloud).</summary>
    public bool UseTls { get; set; }

    /// <summary>Payload codec keys: key ID to base64 AES-256 key (Key Vault in production; absent in Local mode).</summary>
    public Dictionary<string, string> PayloadKeys { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The key ID that encrypts new payloads.</summary>
    public string? CurrentPayloadKeyId { get; set; }
}

/// <summary>DI for the edge Temporal client and <see cref="IEdgeWorkflowClient"/>.</summary>
public static class TemporalClientRegistration
{
    /// <summary>
    /// Registers a lazily connecting <see cref="ITemporalClient"/> with the AutoDev data converter, the tracing interceptor
    /// and the shared runtime. Production requires TLS with an API key and the payload codec keys.
    /// TODO(spec §3.1): mTLS client certificates for Temporal Cloud are not wired; the API key is the only credential built.
    /// </summary>
    public static IServiceCollection AddAutoDevTemporalClient(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<TemporalClientSettings>().Bind(config.GetSection(TemporalClientSettings.Section))
            .Validate(o => !production || (o.UseTls && !string.IsNullOrEmpty(o.ApiKey)), "AutoDev:Temporal needs TLS and an API key in Production")
            .Validate(o => !production || (o.CurrentPayloadKeyId is not null && o.PayloadKeys.ContainsKey(o.CurrentPayloadKeyId)),
                "AutoDev:Temporal payload codec keys are required in Production")
            .ValidateOnStart();
        services.TryAddSingleton<ITemporalClient>(sp =>
        {
            TemporalClientSettings settings = sp.GetRequiredService<IOptions<TemporalClientSettings>>().Value;
            PayloadKeyRing? keys = settings.CurrentPayloadKeyId is { } current
                ? new PayloadKeyRing(current, settings.PayloadKeys.ToDictionary(k => k.Key, k => Convert.FromBase64String(k.Value), StringComparer.Ordinal))
                : null;
            return TemporalClient.CreateLazy(new TemporalClientConnectOptions(settings.Address)
            {
                Namespace = settings.Namespace,
                ApiKey = settings.ApiKey,
                Tls = settings.UseTls ? new TlsOptions() : null,
                DataConverter = AutoDevDataConverter.Create(keys),
                Interceptors = [TemporalTelemetry.CreateInterceptor()],
                LoggerFactory = sp.GetRequiredService<ILoggerFactory>(),
                Runtime = TemporalTelemetry.Runtime,
            });
        });
        services.TryAddSingleton<IEdgeWorkflowClient, TemporalEdgeWorkflowClient>();
        return services;
    }
}
