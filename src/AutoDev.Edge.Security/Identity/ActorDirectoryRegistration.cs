using Azure.Core;
using Azure.Identity;
using AutoDev.Edge.Security.Verification;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AutoDev.Edge.Security.Identity;

/// <summary>DI for <see cref="IActorDirectory"/> (dispatcher and approval signer).</summary>
public static class ActorDirectoryRegistration
{
    /// <summary>
    /// Local: <see cref="InMemoryActorDirectory"/>. Production: <see cref="GraphActorDirectory"/> with the workload identity;
    /// start-up fails when no role groups are configured. Requires <c>AddSlackVerification</c> for the Slack bot token.
    /// </summary>
    public static IServiceCollection AddAutoDevActorDirectory(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<DirectoryOptions>().Bind(config.GetSection(DirectoryOptions.Section))
            .Validate(o => o.RoleNamesValid(), "AutoDev:Directory has an unknown role name")
            .Validate(o => !production || o.RoleGroups.Count > 0, "AutoDev:Directory:RoleGroups is required in Production")
            .Validate(o => !production || (o.LocalSlackUsers.Count == 0 && o.LocalRoles.Count == 0), "Local directory entries are not allowed in Production")
            .ValidateOnStart();
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<DirectoryOptions>>().Value);

        if (!production)
        {
            services.TryAddSingleton<IActorDirectory>(sp => new InMemoryActorDirectory(sp.GetRequiredService<DirectoryOptions>()));
            return services;
        }

        services.AddMemoryCache();
        services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
        services.AddHttpClient(nameof(GraphActorDirectory))
            .AddTypedClient<IActorDirectory>((http, sp) => new GraphActorDirectory(http, sp.GetRequiredService<TokenCredential>(),
                sp.GetRequiredService<IMemoryCache>(), sp.GetRequiredService<DirectoryOptions>(), sp.GetRequiredService<SlackOptions>()));
        return services;
    }
}
