using Azure.Core;
using Azure.Identity;
using AutoDev.Contracts.Activities;
using AutoDev.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Activities.FinOps;

/// <summary>DI and worker registration of the <c>autodev.finops</c> pool (spec Sections 3.1 and 10.10).</summary>
public static class FinOpsServiceCollectionExtensions
{
    /// <summary>
    /// Registers FinOps. Local uses <see cref="FakeClaudeCostClient"/> and a user-secrets key unless <c>AutoDev:FinOps:Api</c>
    /// is <c>Anthropic</c>; Production reads the Admin key from its Key Vault secret and fails start-up without it.
    /// </summary>
    public static IServiceCollection AddAutoDevFinOps(this IServiceCollection services, IConfiguration config)
    {
        bool production = string.Equals(config["AutoDev:Mode"], AutoDevModes.Production, StringComparison.OrdinalIgnoreCase);
        string api = config[$"{FinOpsOptions.Section}:Api"] ?? (production ? "Anthropic" : "Fake");
        if (production && api != "Anthropic") throw new InvalidOperationException("Production uses the Anthropic Admin API (AutoDev:FinOps:Api)");

        services.AddAutoDevData(config);
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<FinOpsOptions>().Bind(config.GetSection(FinOpsOptions.Section))
            .Validate(o => o.DriftAlertPercent > 0, "AutoDev:FinOps:DriftAlertPercent must be positive")
            .Validate(o => !production || (o.AdminKeySecrets.Count > 0 && o.AdminKey is null), "Production reads the Admin key only from Key Vault")
            .ValidateOnStart();

        if (production)
        {
            services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
            services.TryAddSingleton<IAdminKeyProvider, KeyVaultAdminKeyProvider>();
        }
        else
        {
            services.TryAddSingleton<IAdminKeyProvider, ConfiguredAdminKeyProvider>();
        }

        switch (api)
        {
            case "Fake":
                services.TryAddSingleton<FakeClaudeCostClient>();
                services.TryAddSingleton<IClaudeCostClient>(sp => sp.GetRequiredService<FakeClaudeCostClient>());
                break;
            case "Anthropic":
                services.AddHttpClient<IClaudeCostClient, ClaudeCostReportClient>((sp, http) => http.BaseAddress = sp.GetRequiredService<IOptions<FinOpsOptions>>().Value.AdminApiBaseUrl)
                    .AddStandardResilienceHandler();
                break;
            default:
                throw new InvalidOperationException($"Unknown AutoDev:FinOps:Api {api}");
        }
        services.TryAddScoped<IFinOpsActivities, FinOpsActivities>();
        return services;
    }

    /// <summary>Registers <see cref="IFinOpsActivities"/> on the hosted worker, by interface type (F-NOTES).</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevFinOpsActivities(this ITemporalWorkerServiceOptionsBuilder builder)
    {
        builder.Services.TryAddScoped<IFinOpsActivities, FinOpsActivities>();
        return builder.ApplyTemporalActivities(typeof(IFinOpsActivities));
    }
}
