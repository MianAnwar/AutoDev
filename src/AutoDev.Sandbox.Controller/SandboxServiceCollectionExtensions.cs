using AutoDev.Contracts.Activities;
using AutoDev.GitHubApps;
using AutoDev.Policy;
using AutoDev.Sandbox.Controller.Activities;
using AutoDev.Sandbox.Controller.Attempts;
using AutoDev.Sandbox.Controller.Client;
using AutoDev.Sandbox.Controller.Lifecycle;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Controller.Repos;
using AutoDev.Sandbox.Controller.Verification;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using k8s;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Sandbox.Controller;

/// <summary>DI registration for the sandbox controller, <c>repo-fetcher</c> and <c>verify-runner</c> (scaffold convention).</summary>
public static class SandboxServiceCollectionExtensions
{
    /// <summary>
    /// Registers provisioning, repo fetching, the <c>sandboxd</c> connector, lifecycle, verification, the activities (by
    /// interface type) and the TTL reaper. <c>AutoDev:Mode</c> = Production uses Kata pods on Kubernetes, GitHub through the
    /// proxy and the run-token key from Key Vault, and fails start-up without their settings; Local uses a local
    /// <c>sandboxd</c>, local repositories and a key from user-secrets. The host also calls <c>AddAutoDevData</c> for the
    /// artifact store, and the sandbox role maps the attempt API with
    /// <see cref="SandboxAttemptEndpoints.MapAutoDevSandboxAttemptApi"/>. Every <c>Bind</c> carries the PHI-fixture deny-list
    /// of the policy bundle (finding HYG-1): a host that calls <c>AddAutoDevPolicy</c> first shares its policy source;
    /// otherwise this registers one from <c>AutoDev:Policy:PolicyPath</c>, which start-up requires.
    /// </summary>
    public static IServiceCollection AddAutoDevSandbox(this IServiceCollection services, IConfiguration config)
    {
        string mode = config["AutoDev:Mode"] ?? "Local";
        bool production = string.Equals(mode, "Production", StringComparison.OrdinalIgnoreCase);
        if (!production && !string.Equals(mode, "Local", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("AutoDev:Mode must be Local or Production");
        IConfigurationSection section = config.GetSection(SandboxOptions.Section);
        string provisioner = section["Provisioner"] ?? (production ? "Kubernetes" : "Local");
        string repoSource = section["RepoSource"] ?? (production ? "GitHub" : "Local");
        if (production && provisioner != "Kubernetes") throw new InvalidOperationException("Production runs sandboxes only as Kata pods on Kubernetes");

        services.AddOptions<SandboxOptions>().Bind(section)
            .Validate(o => o.MaxLifetime > TimeSpan.Zero && o.MaxLifetime <= TimeSpan.FromHours(2), "AutoDev:Sandbox:MaxLifetime must be at most 2 h")
            .Validate(o => provisioner != "Kubernetes" || (o.Image is { } image && image.Contains("@sha256:", StringComparison.Ordinal) && o.ImageAllowlist.Contains(image)),
                "AutoDev:Sandbox:Image must be pinned by digest and allowlisted")
            .Validate(o => provisioner != "Kubernetes" || (o.ClientCertificatePath is not null && o.ClientKeyPath is not null && o.ServerCaPath is not null && o.TlsCsiAttributes.Count > 0 && o.ControllerIdentities.Count > 0),
                "AutoDev:Sandbox mTLS settings are required for Kubernetes sandboxes")
            .Validate(o => !production || o.RunTokenKeyVaultUri is not null, "AutoDev:Sandbox:RunTokenKeyVaultUri is required in Production")
            .Validate(o => !production || o.RunTokenKey is null, "AutoDev:Sandbox:RunTokenKey must not be set in Production (Key Vault only)")
            .Validate(o => repoSource != "GitHub" || o.GitHubProxy is not null, "AutoDev:Sandbox:GitHubProxy is required for the GitHub repo source")
            .Validate(o => repoSource != "GitHub" || GitHubAppServices.IsValid(o.GitHubApp, production), "AutoDev:Sandbox:GitHubApp is incomplete")
            .Validate(o => provisioner != "Local" || o.LocalLauncher != "Process" || o.SandboxdAssemblyPath is not null, "AutoDev:Sandbox:SandboxdAssemblyPath is required for the Process launcher")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        if (!services.Any(d => d.ServiceType == typeof(IPolicySource)))
        {
            services.AddOptions<PolicyOptions>().Bind(config.GetSection(PolicyOptions.Section))
                .Validate(o => Directory.Exists(o.PolicyPath), "AutoDev:Policy:PolicyPath must name the autodev-policy directory (the PHI-fixture deny-list)")
                .ValidateOnStart();
            services.AddSingleton<IPolicySource, FilePolicySource>();
        }

        switch (provisioner)
        {
            case "Kubernetes":
                services.TryAddSingleton<IKubernetes>(_ => new Kubernetes(KubernetesClientConfiguration.IsInCluster()
                    ? KubernetesClientConfiguration.InClusterConfig()
                    : KubernetesClientConfiguration.BuildConfigFromConfigFile()));
                services.AddSingleton<ISandboxProvisioner, KubernetesSandboxProvisioner>();
                break;
            case "Local":
                if (section["LocalLauncher"] == "Docker") services.TryAddSingleton<ISandboxdLauncher, DockerSandboxdLauncher>();
                else services.TryAddSingleton<ISandboxdLauncher, ProcessSandboxdLauncher>();
                services.AddSingleton<ISandboxProvisioner, LocalSandboxProvisioner>();
                break;
            case "Fake":
                services.AddSingleton<ISandboxProvisioner, FakeSandboxProvisioner>();
                break;
            default:
                throw new InvalidOperationException($"Unknown AutoDev:Sandbox:Provisioner {provisioner}");
        }

        if (production)
            services.TryAddSingleton<IRunTokenKeyProvider>(sp =>
            {
                SandboxOptions o = sp.GetRequiredService<IOptions<SandboxOptions>>().Value;
                return new KeyVaultRunTokenKeyProvider(new SecretClient(o.RunTokenKeyVaultUri!, new DefaultAzureCredential()), o.RunTokenSecretName, sp.GetRequiredService<TimeProvider>());
            });
        else
            services.TryAddSingleton<IRunTokenKeyProvider, ConfigurationRunTokenKeyProvider>();

        if (repoSource == "GitHub")
        {
            // repo-fetcher binds its own App section and only ever mints contents:read tokens (spec Sections 3.1 and 8.6).
            services.AddHttpClient(GitHubRepoRemote.HttpClientName);
            services.TryAddSingleton<IRepoRemote>(sp =>
            {
                IOptions<SandboxOptions> o = sp.GetRequiredService<IOptions<SandboxOptions>>();
                var handlers = sp.GetRequiredService<IHttpMessageHandlerFactory>();
                InstallationTokenProvider tokens = GitHubAppServices.CreateTokenProvider(o.Value.GitHubApp, production,
                    () => handlers.CreateHandler(GitHubRepoRemote.HttpClientName), sp.GetRequiredService<TimeProvider>(), sp.GetService<TokenCredential>());
                return new GitHubRepoRemote(o, tokens);
            });
        }
        else
        {
            services.TryAddSingleton<IRepoRemote, LocalRepoRemote>();
        }

        services.TryAddSingleton(sp => new SandboxdConnector(sp.GetRequiredService<IOptions<SandboxOptions>>(), sp.GetRequiredService<IRunTokenKeyProvider>(), allowPlainHttp: !production));
        services.TryAddSingleton<GitProcess>();
        services.TryAddSingleton<BundleCache>();
        services.TryAddSingleton<IRepoFetcher, GitRepoFetcher>();
        services.TryAddSingleton<SandboxLifecycle>();
        services.TryAddSingleton<ArtifactWriter>();
        services.TryAddSingleton<VerificationRunner>();
        services.TryAddSingleton(sp => new AttemptApiAuthorizer(sp.GetRequiredService<IOptions<SandboxOptions>>(), production));
        services.AddScoped<ISandboxActivities, SandboxActivities>();
        services.AddScoped<IVerifyActivities, VerifyActivities>();
        if (section.GetValue("ReaperEnabled", true)) services.AddHostedService<SandboxTtlReaper>();
        return services;
    }

    /// <summary>Registers <see cref="ISandboxActivities"/> (<c>autodev.sandbox</c>) on a hosted worker, by interface type.</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevSandboxActivities(this ITemporalWorkerServiceOptionsBuilder builder) =>
        builder.ApplyTemporalActivities<ISandboxActivities>();

    /// <summary>Registers <see cref="IVerifyActivities"/> (<c>autodev.verify</c>) on a hosted worker, by interface type.</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevVerifyActivities(this ITemporalWorkerServiceOptionsBuilder builder) =>
        builder.ApplyTemporalActivities<IVerifyActivities>();
}
