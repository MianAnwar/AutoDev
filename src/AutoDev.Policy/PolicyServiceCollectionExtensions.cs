using AutoDev.Contracts.Activities;
using AutoDev.Data;
using AutoDev.Policy.Activities;
using AutoDev.Policy.Directory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Policy;

/// <summary>DI and Temporal registration for policy evaluation and changeset validation (scaffold convention).</summary>
public static class PolicyServiceCollectionExtensions
{
    /// <summary>
    /// Registers the policy source, evaluator seams and both activity classes. Local mode seeds the fake CODEOWNERS and
    /// role directory from <c>AutoDev:Policy:LocalDirectoryPath</c>. Production takes <see cref="ICodeOwnersSource"/>
    /// (CODEOWNERS at the pinned SHA, Section 8.4) and <see cref="IRoleDirectory"/> (Graph, Section 8.5) from
    /// <c>AddAutoDevIntegrations</c>, registered before or after this call; <see cref="AddAutoDevPolicyActivities"/>
    /// fails start-up without them. Expects <c>AddAutoDevData</c> for the artifact store.
    /// </summary>
    public static IServiceCollection AddAutoDevPolicy(this IServiceCollection services, IConfiguration config)
    {
        bool production = string.Equals(config["AutoDev:Mode"] ?? AutoDevModes.Local, AutoDevModes.Production, StringComparison.OrdinalIgnoreCase);
        services.AddOptions<PolicyOptions>().Bind(config.GetSection(PolicyOptions.Section))
            .Validate(o => System.IO.Directory.Exists(o.PolicyPath), "AutoDev:Policy:PolicyPath must name the autodev-policy directory")
            .Validate(o => !production || o.LocalDirectoryPath is null, "AutoDev:Policy:LocalDirectoryPath is Local mode only")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IPolicySource, FilePolicySource>();
        services.TryAddSingleton<ITrustedKeyProvider, ConfiguredTrustedKeyProvider>();

        if (!production)
        {
            services.TryAddSingleton(sp =>
                sp.GetRequiredService<IOptions<PolicyOptions>>().Value.LocalDirectoryPath is { } path ? LocalDirectory.Load(path) : new LocalDirectory());
            services.TryAddSingleton<ICodeOwnersSource>(sp => sp.GetRequiredService<LocalDirectory>());
            services.TryAddSingleton<IRoleDirectory>(sp => sp.GetRequiredService<LocalDirectory>());
        }

        services.TryAddScoped<IPolicyActivities, PolicyActivities>();
        services.TryAddScoped<IChangesetValidationActivities, ChangesetValidationActivities>();
        return services;
    }

    /// <summary>
    /// Registers <see cref="IPolicyActivities"/> on an <c>autodev.integrations</c> worker. Start-up fails when the
    /// directory seams are missing: Local mode always has them; Production gets them from <c>AddAutoDevIntegrations</c>.
    /// Hosts that only use the evaluator (agents, LLM steps, changeset validation) do not need them.
    /// </summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevPolicyActivities(this ITemporalWorkerServiceOptionsBuilder builder)
    {
        builder.Services.AddOptions<PolicyOptions>()
            .Validate<IServiceProviderIsService>((_, di) => di.IsService(typeof(ICodeOwnersSource)) && di.IsService(typeof(IRoleDirectory)),
                "The policy activities need ICodeOwnersSource and IRoleDirectory (AddAutoDevIntegrations in Production)")
            .ValidateOnStart();
        return builder.ApplyTemporalActivities<IPolicyActivities>();
    }

    /// <summary>Registers <see cref="IChangesetValidationActivities"/> on an <c>autodev.verify</c> worker.</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevChangesetValidationActivities(this ITemporalWorkerServiceOptionsBuilder builder) =>
        builder.ApplyTemporalActivities<IChangesetValidationActivities>();
}
