using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using AutoDev.LlmGateway.Auth;
using AutoDev.LlmGateway.Lanes;
using AutoDev.LlmGateway.Proxy;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Yarp.ReverseProxy.Configuration;

namespace AutoDev.LlmGateway;

/// <summary>DI registration for <c>autodev-llm-gateway</c> (scaffold convention).</summary>
public static class GatewayServiceCollectionExtensions
{
    /// <summary>
    /// Registers lanes, buckets, credentials and the YARP route <c>/v1/**</c> to the Claude API. Production requires
    /// Redis and Key Vault; Local mode uses in-memory buckets and an optional developer key.
    /// </summary>
    public static IServiceCollection AddAutoDevLlmGateway(this IServiceCollection services, IConfiguration config)
    {
        bool production = string.Equals(config["AutoDev:Mode"] ?? "Local", "Production", StringComparison.OrdinalIgnoreCase);
        services.AddOptions<GatewayOptions>().Bind(config.GetSection(GatewayOptions.Section))
            .Validate(o => !production || (o.KeyVaultUri is not null && !string.IsNullOrEmpty(o.RedisConnectionString)),
                "Production needs AutoDev:LlmGateway:KeyVaultUri and RedisConnectionString")
            .Validate(o => !production || string.IsNullOrEmpty(o.LocalApiKey), "LocalApiKey is Local mode only")
            .Validate(o => !o.UseWorkloadIdentityFederation, "TODO(spec §9.1): Workload Identity Federation is not built; use per-workspace keys")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<LaneAdmission>();

        if (production)
        {
            services.TryAddSingleton<IConnectionMultiplexer>(sp =>
                ConnectionMultiplexer.Connect(sp.GetRequiredService<IOptions<GatewayOptions>>().Value.RedisConnectionString!));
            services.TryAddSingleton<ITokenBucketStore, RedisTokenBucketStore>();
            services.TryAddSingleton(sp => new SecretClient(sp.GetRequiredService<IOptions<GatewayOptions>>().Value.KeyVaultUri!, new DefaultAzureCredential()));
            services.TryAddSingleton<ICredentialProvider, KeyVaultCredentialProvider>();
        }
        else
        {
            services.TryAddSingleton<ITokenBucketStore, InMemoryTokenBucketStore>();
            services.TryAddSingleton<ICredentialProvider, LocalCredentialProvider>();
        }

        Uri upstream = config.GetSection(GatewayOptions.Section).Get<GatewayOptions>()?.Upstream ?? new GatewayOptions().Upstream;
        services.AddReverseProxy()
            .LoadFromMemory(
                [new RouteConfig { RouteId = "claude", ClusterId = "anthropic", Match = new RouteMatch { Path = "/v1/{**rest}" } }],
                [new ClusterConfig { ClusterId = "anthropic", Destinations = new Dictionary<string, DestinationConfig> { ["api"] = new() { Address = upstream.ToString() } } }])
            .AddTransforms(GatewayTransforms.Apply);
        return services;
    }
}
