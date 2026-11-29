using AutoDev.Agents.Activities;
using AutoDev.Agents.Harness;
using AutoDev.Agents.Sandbox;
using AutoDev.Contracts.Activities;
using AutoDev.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Temporalio.Extensions.Hosting;

namespace AutoDev.Agents;

/// <summary>DI and Temporal registration for the agent harness and both agent activity interfaces (scaffold convention).</summary>
public static class AgentsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the harness, the PEP-backed runner and the activities. Production uses mTLS gRPC to real
    /// <c>sandboxd</c> pods and re-acquires a retried attempt's sandbox through the controller's attempt API
    /// (<see cref="LeaseAttemptBinder"/>); Local mode can use <see cref="InMemorySandbox"/>, rebuilt in process by
    /// <see cref="InMemorySandboxBinder"/>. Expects <c>AddAutoDevData</c>,
    /// <c>AddAutoDevPolicy</c> and <c>AddAutoDevLlmSteps</c> (for the Claude client and the config bundle).
    /// </summary>
    public static IServiceCollection AddAutoDevAgents(this IServiceCollection services, IConfiguration config)
    {
        bool production = string.Equals(config["AutoDev:Mode"] ?? AutoDevModes.Local, AutoDevModes.Production, StringComparison.OrdinalIgnoreCase);
        services.AddOptions<AgentOptions>().Bind(config.GetSection(AgentOptions.Section))
            .Validate(o => KeyLength(o) >= 32, "AutoDev:Agents:RunTokenKeyBase64 must be a base64 key of at least 32 bytes")
            .Validate(o => o.Sandbox is "Grpc" or "InMemory", "AutoDev:Agents:Sandbox must be Grpc or InMemory")
            .Validate(o => !production || (o.Sandbox == "Grpc" && o.ClientCertificatePemPath is not null && o.ClientKeyPemPath is not null),
                "Production uses mTLS gRPC to sandboxd (AutoDev:Agents:ClientCertificatePemPath and ClientKeyPemPath)")
            .Validate(o => o.Sandbox != "Grpc" || ControllerEndpointValid(o.SandboxControllerEndpoint, production),
                "Grpc needs AutoDev:Agents:SandboxControllerEndpoint, an absolute URI (https in Production)")
            // TODO(spec §5.6): tool profile B (text editor plus bash with the argv grammar) if the Section 9.3 test rejects strict tools.
            .Validate(o => o.ToolProfile == "A", "Only tool profile A is implemented")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<KillSwitchGate>();

        string sandbox = config[$"{AgentOptions.Section}:Sandbox"] ?? "InMemory";
        if (sandbox == "Grpc")
        {
            services.TryAddSingleton<ISandboxGatewayFactory, GrpcSandboxGatewayFactory>();
            services.TryAddSingleton<ISandboxBinder>(sp => LeaseAttemptBinder.Create(sp.GetRequiredService<IOptions<AgentOptions>>().Value));
        }
        else
        {
            services.TryAddSingleton(sp => new InMemorySandbox(sp.GetRequiredService<IOptions<AgentOptions>>().Value.RunTokenKey()));
            services.TryAddSingleton<ISandboxGatewayFactory>(sp => sp.GetRequiredService<InMemorySandbox>());
            services.TryAddSingleton<ISandboxBinder, InMemorySandboxBinder>();
        }

        services.TryAddScoped<AgentHarness>();
        services.TryAddScoped<AgentRunner>();
        services.TryAddScoped<IExploreAgentActivities, ExploreAgentActivities>();
        services.TryAddScoped<IImplementAgentActivities, ImplementAgentActivities>();
        return services;
    }

    /// <summary>Registers <see cref="IExploreAgentActivities"/> on an <c>autodev.agents.explore</c> worker.</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevExploreAgentActivities(this ITemporalWorkerServiceOptionsBuilder builder) =>
        builder.ApplyTemporalActivities<IExploreAgentActivities>();

    /// <summary>Registers <see cref="IImplementAgentActivities"/> on an <c>autodev.agents.implement</c> worker.</summary>
    public static ITemporalWorkerServiceOptionsBuilder AddAutoDevImplementAgentActivities(this ITemporalWorkerServiceOptionsBuilder builder) =>
        builder.ApplyTemporalActivities<IImplementAgentActivities>();

    private static bool ControllerEndpointValid(string? endpoint, bool production) =>
        Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttps || (!production && uri.Scheme == Uri.UriSchemeHttp));

    private static int KeyLength(AgentOptions options)
    {
        try { return options.RunTokenKey().Length; }
        catch (FormatException) { return 0; }
    }
}
