using AutoDev.Contracts.Model;
using AutoDev.Data;
using AutoDev.Dispatcher.Relay;
using AutoDev.Edge.Security;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Signing;
using AutoDev.Edge.Security.Temporal;
using AutoDev.Edge.Security.Verification;
using AutoDev.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AutoDev.Dispatcher;

/// <summary>
/// <c>autodev-dispatcher</c> (spec Sections 3.1 and 10.1): a worker that relays inbox rows to Temporal as inbox refs, signs
/// <c>RegisterMessage</c> and webhook envelopes with its own key, resolves requesters, and relays the outbox.
/// </summary>
public static class DispatcherApp
{
    /// <summary>Builds the host.</summary>
    public static IHost Build(string[] args)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        builder.AddAutoDevObservability("autodev-dispatcher");
        builder.Services.AddAutoDevData(builder.Configuration);
        builder.Services.AddAutoDevDispatcher(builder.Configuration);
        return builder.Build();
    }

    /// <summary>Registers the relay, its collaborators, the envelope key, the directory and the Temporal client.</summary>
    public static IServiceCollection AddAutoDevDispatcher(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<DispatcherOptions>().Bind(config.GetSection(DispatcherOptions.Section))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Tenant), "AutoDev:Dispatcher:Tenant is required")
            .Validate(o => o.BatchSize > 0 && o.Concurrency > 0 && o.LeaseFor > TimeSpan.Zero, "AutoDev:Dispatcher batch settings must be positive")
            .Validate(o => o.PurgeInterval > TimeSpan.Zero && o.ActorTokenPurgeInterval > TimeSpan.Zero
                && o.ActorTokenPurgeInterval <= Contracts.Security.VerifiedActorToken.MaxLifetime, "AutoDev:Dispatcher purge intervals must be positive, tokens at most 5 min")
            .Validate(o => o.EnvelopeLifetime > TimeSpan.Zero && o.EnvelopeLifetime <= Contracts.Security.SignalEnvelopes.MaxLifetime,
                "AutoDev:Dispatcher:EnvelopeLifetime must be at most 72 h")
            .ValidateOnStart();
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<DispatcherOptions>>().Value);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSlackVerification(config);
        services.AddAutoDevActorDirectory(config);
        services.AddAutoDevTokenSigner(config, DispatcherOptions.EnvelopeKeySection, KeyPurpose.SignalEnvelope);
        services.AddAutoDevTemporalClient(config);
        services.TryAddSingleton<IntakeGate>();
        services.TryAddSingleton<InboxDispatcher>();
        services.AddSingleton<InboxRelayService>();
        services.AddHostedService(sp => sp.GetRequiredService<InboxRelayService>());
        if (!production)
        {
            services.TryAddSingleton<IOutboxPublisher, LocalOutboxPublisher>();
            services.AddHostedService<OutboxRelayService>();
        }
        return services;
    }
}
