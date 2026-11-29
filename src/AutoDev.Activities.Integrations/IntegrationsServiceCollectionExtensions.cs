using AutoDev.Activities.Integrations.Approvers;
using AutoDev.Activities.Integrations.Artifacts;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Activities.Integrations.Ingest;
using AutoDev.Activities.Integrations.Jira;
using AutoDev.Activities.Integrations.Ledger;
using AutoDev.Activities.Integrations.Ops;
using AutoDev.Activities.Integrations.Repo;
using AutoDev.Activities.Integrations.WorkContext;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data;
using AutoDev.GitHubApps;
using AutoDev.GitHubApps.Directory;
using AutoDev.Policy.Directory;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Keys.Cryptography;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using SlackNet;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Activities.Integrations;

/// <summary>DI and worker registration of the <c>autodev.integrations</c> pool (spec Section 3.1).</summary>
public static class IntegrationsServiceCollectionExtensions
{
    /// <summary>The named HttpClient of the read-only GitHub App.</summary>
    public const string GitHubReaderClientName = "autodev-github-reader";

    /// <summary>The named HttpClient of the Microsoft Graph role directory.</summary>
    public const string GraphRoleDirectoryClientName = "autodev-graph-roles";

    /// <summary>
    /// Registers chat, Jira, ingest, artifacts and artifact facts, ledger, control, repo, work context and ops services.
    /// Local uses the fake chat channels, Jira and GitHub reader and an in-process lease signer; Production uses Slack,
    /// Teams, Jira Cloud, the read-only GitHub App and the Key Vault lease key, and fails start-up without their settings.
    /// Production also provides Policy's directory seams: CODEOWNERS through the read-only GitHub reader and roles through
    /// Microsoft Graph. They win in either call order with <c>AddAutoDevPolicy</c>, which checks them on start; Local keeps
    /// Policy's LocalDirectory. The host registers the Temporal client (repo coordinator and visibility) and, for Teams,
    /// the Bot Connector <c>ConversationClient</c>.
    /// </summary>
    public static IServiceCollection AddAutoDevIntegrations(this IServiceCollection services, IConfiguration config)
    {
        bool production = string.Equals(config["AutoDev:Mode"], AutoDevModes.Production, StringComparison.OrdinalIgnoreCase);
        services.AddAutoDevData(config);
        services.AddAutoDevPrincipalDirectory(config);
        services.TryAddSingleton(TimeProvider.System);
        if (production) services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());

        string chat = config[$"{ChatOptions.Section}:Channels"] ?? (production ? "Live" : "Fake");
        string jira = config[$"{JiraOptions.Section}:Client"] ?? (production ? "Live" : "Fake");
        string reader = config[$"{GitHubReaderOptions.Section}:Api"] ?? (production ? "GitHub" : "Fake");
        if (production && (chat != "Live" || jira != "Live" || reader != "GitHub")) throw new InvalidOperationException("Production uses the live chat, Jira and GitHub clients");

        services.AddOptions<ChatOptions>().Bind(config.GetSection(ChatOptions.Section))
            .Validate(o => o.PortalBaseUrl.Scheme == Uri.UriSchemeHttps, "AutoDev:Chat:PortalBaseUrl must be https")
            .Validate(o => chat != "Live" || (o.OpsChannel.Length > 0 && (o.SlackBotTokenSecret is not null || (!production && o.SlackBotToken is not null))),
                "AutoDev:Chat needs OpsChannel and the Slack bot token secret")
            .Validate(o => chat != "Live" || (o.TeamsServiceUrl is not null && o.TeamsBotId is not null && o.TeamsTenantId is not null), "AutoDev:Chat needs the Teams settings")
            .ValidateOnStart();
        services.AddOptions<JiraOptions>().Bind(config.GetSection(JiraOptions.Section))
            .Validate(o => jira != "Live" || o.BaseUrl is not null, "AutoDev:Jira:BaseUrl is required")
            .Validate(o => jira != "Live" || o.Auth == JiraAuthMode.Entra || (o.Email is not null && (o.ApiTokenSecret is not null || (!production && o.ApiToken is not null))),
                "AutoDev:Jira needs an email and the API token secret")
            .ValidateOnStart();
        services.AddOptions<ControlOptions>().Bind(config.GetSection(ControlOptions.Section))
            .Validate(o => !production || (o.PolicyVersion.Length > 0 && o.TrustedKeys.Count > 0 && o.LeaseSigningKeyId is not null), "AutoDev:Control is incomplete")
            .ValidateOnStart();
        services.AddOptions<WorkContextOptions>().Bind(config.GetSection(WorkContextOptions.Section));
        services.AddOptions<ArtifactFactsOptions>().Bind(config.GetSection(ArtifactFactsOptions.Section))
            .Validate(o => o.DraftPrEstimateUsd >= 0, "AutoDev:ArtifactFacts:DraftPrEstimateUsd must not be negative")
            .ValidateOnStart();
        services.AddOptions<RoleDirectoryOptions>().Bind(config.GetSection(RoleDirectoryOptions.Section))
            .Validate(o => o.IsValid(), "AutoDev:Directory:TeamRoleGroups has an unknown role or a group without {team}")
            .Validate(o => !production || o.TeamRoleGroups.Count > 0, "AutoDev:Directory:TeamRoleGroups is required in Production")
            .ValidateOnStart();
        services.AddOptions<GitHubReaderOptions>().Bind(config.GetSection(GitHubReaderOptions.Section))
            .Validate(o => reader != "GitHub" || GitHubAppServices.IsValid(o.App, production), "AutoDev:GitHubReader:App is incomplete")
            .ValidateOnStart();

        services.TryAddSingleton<ArtifactWriter>();
        services.TryAddSingleton<ProvenanceRenderer>();
        services.TryAddSingleton<OutboundPosts>();
        services.TryAddSingleton<RawBodyReader>();
        services.TryAddSingleton<GuardrailService>();
        services.TryAddSingleton<SideEffectGate>();
        services.TryAddSingleton(sp => new CardLinks(sp.GetRequiredService<IOptions<ChatOptions>>().Value.PortalBaseUrl));
        services.TryAddSingleton<CardComposer>();
        services.TryAddSingleton<ChatChannels>();
        services.TryAddSingleton<LocalSigners>();
        AddChat(services, chat, production);
        AddJira(services, jira);
        AddGitHubReader(services, reader, production);
        AddSigners(services, production);
        if (production) AddApproverDirectory(services);
        services.TryAddSingleton<IRepoCoordinatorClient, TemporalRepoCoordinatorClient>();
        services.TryAddSingleton<ICaseVisibility, TemporalCaseVisibility>();

        services.TryAddScoped<IngestActivities>();
        services.TryAddScoped<IIngestActivities>(sp => sp.GetRequiredService<IngestActivities>());
        services.TryAddScoped<IChatActivities, ChatActivities>();
        services.TryAddScoped<IJiraActivities, JiraActivities>();
        services.TryAddScoped<IArtifactActivities, ArtifactActivities>();
        services.TryAddScoped<IArtifactFactsActivities, ArtifactFactsActivities>();
        services.TryAddScoped<ILedgerActivities, LedgerActivities>();
        services.TryAddScoped<IRepoActivities, RepoActivities>();
        services.TryAddScoped<IWorkContextActivities, WorkContextActivities>();
        services.TryAddScoped<IControlActivities, ControlActivities>();
        services.TryAddScoped<IOpsActivities, OpsActivities>();
        return services;
    }

    /// <summary>Registers the ten <c>autodev.integrations</c> activity interfaces on the hosted worker, by interface type (F-NOTES).</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevIntegrationActivities(this ITemporalWorkerServiceOptionsBuilder builder)
    {
        foreach (Type type in ActivityInterfaces) builder.ApplyTemporalActivities(type);
        return builder;
    }

    /// <summary>The interfaces this pool implements.</summary>
    public static IReadOnlyList<Type> ActivityInterfaces { get; } =
    [
        typeof(IChatActivities), typeof(IJiraActivities), typeof(IIngestActivities), typeof(IArtifactActivities), typeof(ILedgerActivities),
        typeof(IRepoActivities), typeof(IWorkContextActivities), typeof(IControlActivities), typeof(IOpsActivities), typeof(IArtifactFactsActivities),
    ];

    private static void AddChat(IServiceCollection services, string mode, bool production)
    {
        switch (mode)
        {
            case "Fake":
                services.AddSingleton<IChatChannel>(sp => new FakeChatChannel(ChatPlatform.Slack, sp.GetRequiredService<CardLinks>().Host));
                services.AddSingleton<IChatChannel>(sp => new FakeChatChannel(ChatPlatform.Teams, sp.GetRequiredService<CardLinks>().Host));
                break;
            case "Live":
                services.AddSingleton<IChatChannel>(sp =>
                {
                    ChatOptions o = sp.GetRequiredService<IOptions<ChatOptions>>().Value;
                    string token = o.SlackBotTokenSecret is { } secretUri ? ReadSecret(secretUri, sp.GetRequiredService<TokenCredential>()) : o.SlackBotToken!;
                    ISlackApiClient slack = new SlackServiceBuilder().UseApiToken(token).GetApiClient();
                    return new SlackChannel(slack, new SlackBlockKitRenderer(o.PortalBaseUrl.Host));
                });
                // TODO(spec §3.1): the integration phase registers Microsoft.Teams.Core's ConversationClient with Bot Connector
                // authentication (single-tenant bot, managed identity) in the worker host.
                services.AddSingleton<IChatChannel>(sp =>
                {
                    ChatOptions o = sp.GetRequiredService<IOptions<ChatOptions>>().Value;
                    return new TeamsChannel(sp.GetRequiredService<Microsoft.Teams.Core.ConversationClient>(), new AdaptiveCardRenderer(o.PortalBaseUrl.Host),
                        o.TeamsServiceUrl!, o.TeamsBotId!, o.TeamsTenantId!);
                });
                break;
            default:
                throw new InvalidOperationException($"Unknown AutoDev:Chat:Channels {mode}");
        }
        if (production && mode != "Live") throw new InvalidOperationException("Production uses live chat channels");
    }

    private static void AddJira(IServiceCollection services, string mode)
    {
        switch (mode)
        {
            case "Fake":
                services.TryAddSingleton<FakeJiraClient>();
                services.TryAddSingleton<IJiraClient>(sp => sp.GetRequiredService<FakeJiraClient>());
                break;
            case "Live":
                services.AddTransient(sp => new JiraAuthHandler(sp.GetRequiredService<IOptions<JiraOptions>>(), sp.GetService<TokenCredential>(), sp.GetRequiredService<TimeProvider>()));
                services.AddHttpClient<IJiraClient, JiraRestClient>((sp, http) => http.BaseAddress = sp.GetRequiredService<IOptions<JiraOptions>>().Value.BaseUrl)
                    .AddHttpMessageHandler<JiraAuthHandler>()
                    // Writes are retried by Temporal after a search-first check, never inside the handler (no duplicate issues or comments).
                    .AddStandardResilienceHandler(o => o.Retry.DisableForUnsafeHttpMethods());
                break;
            default:
                throw new InvalidOperationException($"Unknown AutoDev:Jira:Client {mode}");
        }
    }

    private static void AddGitHubReader(IServiceCollection services, string mode, bool production)
    {
        switch (mode)
        {
            case "Fake":
                services.TryAddSingleton<FakeGitHubReader>();
                services.TryAddSingleton<IGitHubReader>(sp => sp.GetRequiredService<FakeGitHubReader>());
                break;
            case "GitHub":
                services.AddHttpClient(GitHubReaderClientName);
                services.TryAddSingleton<IGitHubReader>(sp =>
                {
                    var handlers = sp.GetRequiredService<IHttpMessageHandlerFactory>();
                    return new OctokitGitHubReader(GitHubAppServices.CreateFactory(sp.GetRequiredService<IOptions<GitHubReaderOptions>>().Value.App, production,
                        () => handlers.CreateHandler(GitHubReaderClientName), sp.GetRequiredService<TimeProvider>(), sp.GetService<TokenCredential>()));
                });
                break;
            default:
                throw new InvalidOperationException($"Unknown AutoDev:GitHubReader:Api {mode}");
        }
    }

    // Replace, not TryAdd: these are the only Production implementations, whatever was registered before.
    private static void AddApproverDirectory(IServiceCollection services)
    {
        services.AddHttpClient(GraphRoleDirectoryClientName);
        services.Replace(ServiceDescriptor.Singleton<ICodeOwnersSource>(sp => new GitHubCodeOwnersSource(sp.GetRequiredService<IGitHubReader>())));
        services.Replace(ServiceDescriptor.Singleton<IRoleDirectory>(sp => new GraphRoleDirectory(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(GraphRoleDirectoryClientName), sp.GetRequiredService<TokenCredential>(),
            sp.GetRequiredService<IGitHubReader>(), sp.GetRequiredService<IPrincipalDirectory>(), sp.GetRequiredService<IOptions<RoleDirectoryOptions>>())));
    }

    private static void AddSigners(IServiceCollection services, bool production)
    {
        if (production)
        {
            services.AddSingleton<ITokenSigner>(sp =>
            {
                ControlOptions o = sp.GetRequiredService<IOptions<ControlOptions>>().Value;
                return new KeyVaultEs256Signer(new CryptographyClient(o.LeaseSigningKeyId!, sp.GetRequiredService<TokenCredential>()), o.LeaseKeyId, KeyPurpose.LeaseSignal);
            });
        }
        else
        {
            services.AddSingleton<ITokenSigner>(_ => EcdsaTokenSigner.Generate("lease-local", KeyPurpose.LeaseSignal));
        }
    }

    private static string ReadSecret(Uri secretUri, TokenCredential credential)
    {
        var id = new KeyVaultSecretIdentifier(secretUri);
        return new SecretClient(id.VaultUri, credential).GetSecret(id.Name, id.Version).Value.Value;
    }
}
