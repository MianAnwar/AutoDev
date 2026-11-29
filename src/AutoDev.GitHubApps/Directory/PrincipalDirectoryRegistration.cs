using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoDev.GitHubApps.Directory;

/// <summary>DI registration of the configured principal directory (spec Section 8.5), shared by the Writer and the integrations pool.</summary>
public static class PrincipalDirectoryRegistration
{
    /// <summary>Registers <see cref="ConfiguredPrincipalDirectory"/> bound from <c>AutoDev:Directory</c>.</summary>
    public static IServiceCollection AddAutoDevPrincipalDirectory(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<DirectoryOptions>().Bind(config.GetSection(DirectoryOptions.Section));
        services.TryAddSingleton<IPrincipalDirectory, ConfiguredPrincipalDirectory>();
        return services;
    }
}
