using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Keys.Cryptography;
using AutoDev.Edge.Security;
using AutoDev.GitHubApps;
using AutoDev.Governor.GitHub;
using AutoDev.Governor.Service;
using AutoDev.Observability;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AutoDev.Governor;

/// <summary>
/// <c>autodev-governor</c> (spec Sections 3.1, 8.4 and 8.10): the separate Governor GitHub App that posts the required check
/// <c>autodev/governance</c>. Runs at least 3 replicas in production (deployment, integration phase).
/// </summary>
public static class GovernorApp
{
    /// <summary>Builds the host.</summary>
    public static WebApplication Build(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        builder.AddAutoDevObservability("autodev-governor");
        builder.Services.AddAutoDevGovernor(builder.Configuration);
        WebApplication app = builder.Build();
        app.MapAutoDevHealth();
        app.MapPost("/github/webhooks", GovernorWebhook.HandleAsync);
        return app;
    }

    /// <summary>
    /// Registers the evaluator, queue, worker and reconciler. Production: Octokit with app JWTs signed by the Key Vault key;
    /// start-up fails without the app settings. Local: the in-memory GitHub fake.
    /// </summary>
    public static IServiceCollection AddAutoDevGovernor(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<GovernorOptions>().Bind(config.GetSection(GovernorOptions.Section))
            .Validate(o => !production || !string.IsNullOrEmpty(o.WebhookSecret), "AutoDev:Governor:WebhookSecret is required in Production")
            .Validate(o => !production || (!string.IsNullOrEmpty(o.AppClientId) && o.InstallationId > 0 && o.AppKeyUri is not null),
                "AutoDev:Governor app settings (AppClientId, InstallationId, AppKeyUri) are required in Production")
            .Validate(o => !production || string.IsNullOrEmpty(o.LocalAppPrivateKeyPem), "A PEM app key is not allowed in Production")
            .Validate(o => o.ConfigRepos.Count == 0 || (o.AiPlatformTeam.Contains('/') && o.SecurityTeam.Contains('/') && o.RaiBoardTeam.Contains('/')),
                "AutoDev:Governor teams must be org/team-slug")
            .ValidateOnStart();
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<GovernorOptions>>().Value);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<GovernorQueue>();
        services.TryAddSingleton<GovernorEvaluator>();

        if (production)
        {
            services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
            services.TryAddSingleton<IGitHubAppJwtSigner>(sp => new KeyVaultGitHubAppJwtSigner(
                new CryptographyClient(sp.GetRequiredService<GovernorOptions>().AppKeyUri!, sp.GetRequiredService<TokenCredential>())));
            services.TryAddSingleton<GitHubAppTokens>();
            services.TryAddSingleton<IGovernorGitHub, OctokitGovernorGitHub>();
        }
        else
        {
            services.TryAddSingleton<IGovernorGitHub, InMemoryGovernorGitHub>();
        }

        services.AddHostedService<GovernorWorker>();
        services.AddHostedService<GovernorReconciler>();
        return services;
    }
}
