using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using AutoDev.Data;
using AutoDev.Edge.Security;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Verification;
using AutoDev.Ingress.Dev;
using AutoDev.Ingress.GitHub;
using AutoDev.Ingress.Slack;
using AutoDev.Ingress.Teams;
using AutoDev.Observability;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AutoDev.Ingress;

/// <summary>
/// <c>autodev-ingress</c> (spec Sections 3.1 to 3.3): minimal APIs that verify, persist (raw body to <c>restricted</c>,
/// metadata row to the inbox) and acknowledge. Bodies are never logged; every source has a size cap and a rate limit.
/// </summary>
public static class IngressApp
{
    /// <summary>Builds the host; <paramref name="configure"/> runs after registration, so tests can replace services (configuration comes from <paramref name="args"/>).</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        builder.AddAutoDevObservability("autodev-ingress");
        builder.Services.AddAutoDevData(builder.Configuration);
        builder.Services.AddAutoDevIngress(builder.Configuration);
        configure?.Invoke(builder);
        WebApplication app = builder.Build();
        app.UseRateLimiter();
        app.MapAutoDevHealth();
        app.MapAutoDevIngress();
        return app;
    }

    /// <summary>Registers the verifiers, the inbox writer, the signer client, the modal opener and the per-source rate limits.</summary>
    public static IServiceCollection AddAutoDevIngress(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<IngressOptions>().Bind(config.GetSection(IngressOptions.Section))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Tenant), "AutoDev:Ingress:Tenant is required")
            .Validate(o => !production || !string.IsNullOrEmpty(o.GitHubWebhookSecret), "AutoDev:Ingress:GitHubWebhookSecret is required in Production")
            .ValidateOnStart();
        services.AddSlackVerification(config);
        services.AddTeamsVerification(config);
        services.AddInboxWriter();
        services.AddApprovalSignerClient(config);
        services.TryAddSingleton<IngressPipeline>();
        if (production) services.TryAddSingleton<ISlackModalOpener>(sp => new SlackNetModalOpener(sp.GetRequiredService<SlackOptions>()));
        else services.TryAddSingleton<ISlackModalOpener, LocalModalOpener>();

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            AddSourcePolicy(limiter, "slack", o => o.SlackPermitsPerSecond);
            AddSourcePolicy(limiter, "teams", o => o.TeamsPermitsPerSecond);
            AddSourcePolicy(limiter, "github", o => o.GitHubPermitsPerSecond);
            AddSourcePolicy(limiter, "dev", o => o.DevPermitsPerSecond);
        });
        return services;
    }

    /// <summary>Maps the endpoints; <c>/dev/messages</c> only when <c>AutoDev:Mode=Local</c>.</summary>
    public static IEndpointRouteBuilder MapAutoDevIngress(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/slack/events", SlackEndpoints.EventsAsync).RequireRateLimiting("slack");
        endpoints.MapPost("/slack/interactivity", SlackEndpoints.InteractivityAsync).RequireRateLimiting("slack");
        endpoints.MapPost("/api/messages", TeamsEndpoint.HandleAsync).RequireRateLimiting("teams");
        endpoints.MapPost("/github/webhooks", GitHubEndpoint.HandleAsync).RequireRateLimiting("github");
        if (!EdgeMode.IsProduction(endpoints.ServiceProvider.GetRequiredService<IConfiguration>()))
            endpoints.MapPost("/dev/messages", DevMessagesEndpoint.HandleAsync).RequireRateLimiting("dev");
        return endpoints;
    }

    private static void AddSourcePolicy(RateLimiterOptions limiter, string source, Func<IngressOptions, int> permitsPerSecond) =>
        limiter.AddPolicy(source, http =>
        {
            int permits = Math.Max(1, permitsPerSecond(http.RequestServices.GetRequiredService<IOptions<IngressOptions>>().Value));
            return RateLimitPartition.GetTokenBucketLimiter(source, _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = permits * 2,
                TokensPerPeriod = permits,
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
        });
}
