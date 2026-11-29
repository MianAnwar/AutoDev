using AutoDev.Activities.FinOps;
using AutoDev.Activities.GitHubWriter;
using AutoDev.Activities.Integrations;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.LlmSteps;
using AutoDev.Agents;
using AutoDev.Data;
using AutoDev.Observability;
using AutoDev.Policy;
using AutoDev.Sandbox.Controller;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Options;
using Microsoft.Teams.Core.Hosting;

namespace AutoDev.Hosts.Workers;

/// <summary>
/// The activity worker host (spec Sections 3.1, 10.1 and 11.5): one executable, one Kubernetes deployment per
/// <see cref="WorkerRole"/>. <c>AutoDev:Mode</c> = Production requires exactly one role, <c>BUILD_ID</c> and every library's
/// settings, and fails start-up without them; Local accepts several roles in one process and uses the libraries' fakes.
/// </summary>
public static class WorkerHost
{
    /// <summary>The first argument that runs <see cref="WorkerSmokeCheck"/> instead of the workers.</summary>
    public const string CheckCommand = "check";

    /// <summary>The section of the live Teams channel's Bot Connector identity (Microsoft.Identity.Web shape).</summary>
    public const string TeamsBotSection = "AutoDev:Chat:TeamsBot";

    /// <summary>Directory and file settings that may be relative to the content root (resolved at start).</summary>
    public static IReadOnlyList<string> PathSettings { get; } =
        ["AutoDev:Policy:PolicyPath", "AutoDev:Policy:LocalDirectoryPath", "AutoDev:Llm:ConfigPath", "AutoDev:Llm:LocalScriptPath"];

    /// <summary>
    /// Runs the workers, or the smoke check when the first argument is <see cref="CheckCommand"/>. A configuration error
    /// ends the process with exit code 1 and the exception types and messages only (no stack trace in the pod log); so does
    /// a worker that stopped the host by failing, for example when Temporal is unreachable.
    /// </summary>
    public static async Task<int> RunAsync(string[] args)
    {
        bool check = args.Length > 0 && args[0] == CheckCommand;
        try
        {
            await using WebApplication app = Build(check ? args[1..] : args);
            if (check) return WorkerSmokeCheck.Report(app, Console.Out);
            // Resolved before RunAsync, which disposes the service provider; hosted services are singletons.
            BackgroundService[] services = [.. app.Services.GetServices<IHostedService>().OfType<BackgroundService>()];
            await app.RunAsync();
            return services.Any(s => s.ExecuteTask is { IsFaulted: true }) ? 1 : 0;
        }
        catch (Exception e) when (e is InvalidOperationException or OptionsValidationException or AggregateException)
        {
            await Console.Error.WriteLineAsync($"start-up failed: {Describe(e)}");
            return 1;
        }
    }

    /// <summary>
    /// Builds the host for the roles in <c>AutoDev:Worker:Roles</c>; configuration comes from <paramref name="args"/> as usual.
    /// <paramref name="configure"/> runs after registration, so tests can replace services (as <c>IngressApp.Build</c> allows).
    /// </summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        IConfiguration config = builder.Configuration;
        bool production = IsProduction(config);
        IReadOnlyList<WorkerRole> roles = WorkerRoles.FromConfiguration(config);
        if (production && roles.Count != 1) throw new InvalidOperationException($"Production runs one role per deployment; {WorkerRoles.Section} names {roles.Count}");
        RoleSettingsGuard.Enforce(config, roles, production, Environment.GetEnvironmentVariable);
        ResolvePaths(builder);

        // Fails start-up when an ANTHROPIC_OPEN_TELEMETRY* variable is set (spec Section 7.7).
        builder.AddAutoDevObservability(roles.Count == 1 ? roles[0].Deployment : "autodev-workers");
        AddAreas(builder.Services, config, roles.Aggregate(WorkerAreas.None, (areas, role) => areas | role.Areas), production);

        ActivityWorkerHosting.AddTemporalClient(builder, production);
        string buildId = config["BUILD_ID"] ?? (production ? throw new InvalidOperationException("BUILD_ID is not set") : "local");
        int? slots = config.GetSection(WorkerOptions.Section).Get<WorkerOptions>()?.MaxConcurrentActivities;
        foreach (WorkerRole role in roles) ActivityWorkerHosting.AddActivityWorker(builder.Services, role, buildId, slots);

        bool sandbox = roles.Contains(WorkerRoles.Sandbox);
        if (sandbox) AttemptApiListener.Configure(builder, production);
        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        app.MapAutoDevHealth();
        if (sandbox) AttemptApiListener.Map(app, production);
        return app;
    }

    /// <summary><c>AutoDev:Mode</c>: <c>Local</c> (the default) or <c>Production</c>; anything else fails start-up.</summary>
    public static bool IsProduction(IConfiguration config)
    {
        string mode = config["AutoDev:Mode"] ?? AutoDevModes.Local;
        if (string.Equals(mode, AutoDevModes.Production, StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(mode, AutoDevModes.Local, StringComparison.OrdinalIgnoreCase)) return false;
        throw new InvalidOperationException($"AutoDev:Mode must be {AutoDevModes.Local} or {AutoDevModes.Production}");
    }

    // Each library once, in dependency order: Data and Policy before the libraries that expect them.
    private static void AddAreas(IServiceCollection services, IConfiguration config, WorkerAreas areas, bool production)
    {
        if (areas.HasFlag(WorkerAreas.Data)) services.AddAutoDevData(config);
        if (areas.HasFlag(WorkerAreas.Policy)) services.AddAutoDevPolicy(config);
        if (areas.HasFlag(WorkerAreas.Integrations))
        {
            services.AddAutoDevIntegrations(config);
            AddTeamsConversationClient(services, config, production);
        }
        if (areas.HasFlag(WorkerAreas.GitHubWriter)) services.AddAutoDevGitHubWriter(config);
        if (areas.HasFlag(WorkerAreas.FinOps)) services.AddAutoDevFinOps(config);
        if (areas.HasFlag(WorkerAreas.LlmSteps)) services.AddAutoDevLlmSteps(config);
        if (areas.HasFlag(WorkerAreas.Agents)) services.AddAutoDevAgents(config);
        if (areas.HasFlag(WorkerAreas.Sandbox)) services.AddAutoDevSandbox(config);
    }

    // The live TeamsChannel posts through Microsoft.Teams.Core's ConversationClient with Bot Connector authentication: the
    // single-tenant bot's user-assigned managed identity (spec Section 3.1), configured in AutoDev:Chat:TeamsBot as
    // Microsoft.Identity.Web expects it (TenantId, ClientId, no client secret).
    private static void AddTeamsConversationClient(IServiceCollection services, IConfiguration config, bool production)
    {
        string channels = config[$"{ChatOptions.Section}:Channels"] ?? (production ? "Live" : "Fake");
        if (channels != "Live") return;
        IConfigurationSection bot = config.GetSection(TeamsBotSection);
        if (string.IsNullOrEmpty(bot["ClientId"]) || string.IsNullOrEmpty(bot["TenantId"]))
            throw new InvalidOperationException($"{TeamsBotSection}:ClientId and TenantId are required for the live Teams channel");
        // VERIFY(spec §3.1): Microsoft.Teams.Apps 2.2.1 acquires Bot Connector tokens with the user-assigned managed identity
        // when the section has no ClientCredentials; check it against a single-tenant Azure Bot before the pilot.
        services.AddConversationClient(TeamsBotSection);
    }

    // Relative directories (for example the appsettings.json defaults) resolve against the content root, so the checks
    // that the directories exist do not depend on the folder the process was started from.
    private static void ResolvePaths(WebApplicationBuilder builder)
    {
        var resolved = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (string key in PathSettings)
        {
            if (builder.Configuration[key] is { Length: > 0 } path && !Path.IsPathRooted(path))
                resolved[key] = Path.GetFullPath(path, builder.Environment.ContentRootPath);
        }
        if (resolved.Count > 0) builder.Configuration.AddInMemoryCollection(resolved);
    }

    private static string Describe(Exception e) => e switch
    {
        OptionsValidationException options => string.Join("; ", options.Failures),
        AggregateException aggregate => string.Join("; ", aggregate.InnerExceptions.Select(Describe)),
        _ => e.InnerException is null ? $"{e.GetType().Name}: {e.Message}" : $"{e.GetType().Name}: {e.Message} ({Describe(e.InnerException)})",
    };
}
