using AutoDev.Activities.GitHubWriter.Api;
using AutoDev.Contracts.Activities;
using AutoDev.Data;
using AutoDev.GitHubApps;
using AutoDev.GitHubApps.Directory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Activities.GitHubWriter;

/// <summary>DI and worker registration of the Writer App (<c>autodev.github-write</c>, spec Sections 3.1 and 8.6).</summary>
public static class GitHubWriterServiceCollectionExtensions
{
    /// <summary>The named HttpClient handler pipeline that reaches <c>autodev-github-proxy</c>.</summary>
    public const string HttpClientName = "autodev-github-writer";

    /// <summary>
    /// Registers the Writer. Local uses <see cref="FakeGitHub"/> unless <c>AutoDev:GitHubWriter:Api</c> is <c>GitHub</c>;
    /// Production uses Octokit through the proxy with a Key Vault-signed App JWT and fails start-up without its settings.
    /// </summary>
    public static IServiceCollection AddAutoDevGitHubWriter(this IServiceCollection services, IConfiguration config)
    {
        bool production = string.Equals(config["AutoDev:Mode"], AutoDevModes.Production, StringComparison.OrdinalIgnoreCase);
        string api = config[$"{GitHubWriterOptions.Section}:Api"] ?? (production ? "GitHub" : "Fake");
        if (production && api != "GitHub") throw new InvalidOperationException("Production uses the GitHub API (AutoDev:GitHubWriter:Api)");

        services.AddAutoDevData(config);
        services.AddAutoDevPrincipalDirectory(config);
        services.AddOptions<GitHubWriterOptions>().Bind(config.GetSection(GitHubWriterOptions.Section))
            .Validate(o => !string.IsNullOrWhiteSpace(o.BotOrg), "AutoDev:GitHubWriter:BotOrg is required")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Tenant), "AutoDev:GitHubWriter:Tenant is required")
            .Validate(o => api != "GitHub" || GitHubAppServices.IsValid(o.App, production), "AutoDev:GitHubWriter:App is incomplete")
            .Validate(o => !production || o.App.BaseAddress.Host != "api.github.com", "Production reaches GitHub only through autodev-github-proxy")
            .ValidateOnStart();

        switch (api)
        {
            case "Fake":
                services.TryAddSingleton<FakeGitHub>();
                services.TryAddSingleton<IGitHubWriteApi>(sp => sp.GetRequiredService<FakeGitHub>());
                break;
            case "GitHub":
                services.AddHttpClient(HttpClientName);
                services.TryAddSingleton<IGitHubWriteApi>(sp =>
                {
                    var handlers = sp.GetRequiredService<IHttpMessageHandlerFactory>();
                    GitHubClientFactory factory = GitHubAppServices.CreateFactory(sp.GetRequiredService<IOptions<GitHubWriterOptions>>().Value.App, production,
                        () => handlers.CreateHandler(HttpClientName), sp.GetRequiredService<TimeProvider>(), sp.GetService<Azure.Core.TokenCredential>());
                    return new OctokitGitHubWriteApi(factory);
                });
                break;
            default:
                throw new InvalidOperationException($"Unknown AutoDev:GitHubWriter:Api {api}");
        }
        services.TryAddScoped<IGitHubActivities, GitHubActivities>();
        return services;
    }

    /// <summary>Registers <see cref="IGitHubActivities"/> on the hosted worker, by interface type (F-NOTES).</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevGitHubWriterActivities(this ITemporalWorkerServiceOptionsBuilder builder)
    {
        builder.Services.TryAddScoped<IGitHubActivities, GitHubActivities>();
        return builder.ApplyTemporalActivities(typeof(IGitHubActivities));
    }
}
