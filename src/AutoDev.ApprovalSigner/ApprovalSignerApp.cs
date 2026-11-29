using AutoDev.ApprovalSigner.Minting;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data;
using AutoDev.Edge.Security;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Signing;
using AutoDev.Edge.Security.Verification;
using AutoDev.Observability;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AutoDev.ApprovalSigner;

/// <summary>
/// <c>autodev-approval-signer</c> (spec Sections 3.1, 3.2 and 8.5): an internal API that alone holds the actor-token signing
/// key. In Production only the ingress and portal workload identities may call it.
/// </summary>
public static class ApprovalSignerApp
{
    /// <summary>The authorization policy for edge callers.</summary>
    public const string EdgeCallerPolicy = "edge-callers";

    /// <summary>The largest forwarded request accepted (base64 of a raw chat body).</summary>
    public const long MaxRequestBytes = 2 * 1024 * 1024;

    /// <summary>Builds the host.</summary>
    public static WebApplication Build(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = MaxRequestBytes);
        builder.AddAutoDevObservability("autodev-approval-signer");
        builder.Services.AddAutoDevData(builder.Configuration);
        builder.Services.AddAutoDevApprovalSigner(builder.Configuration);
        WebApplication app = builder.Build();
        app.MapAutoDevHealth();
        app.MapApprovalSigner();
        return app;
    }

    /// <summary>Registers the signer: verifiers, directory, the actor-token key, the minter and caller authentication.</summary>
    public static IServiceCollection AddAutoDevApprovalSigner(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<SignerOptions>().Bind(config.GetSection(SignerOptions.Section))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Tenant), "AutoDev:ApprovalSigner:Tenant is required")
            .Validate(o => !production || (o.AllowedCallerAppIds.Count > 0 && !string.IsNullOrEmpty(o.CallerAuthority) && !string.IsNullOrEmpty(o.CallerAudience)),
                "AutoDev:ApprovalSigner caller authentication settings are required in Production")
            .Validate(o => !production || !string.IsNullOrEmpty(o.ActorHashKey), "AutoDev:ApprovalSigner:ActorHashKey is required in Production")
            .ValidateOnStart();
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<SignerOptions>>().Value);
        services.AddSlackVerification(config);
        services.AddTeamsVerification(config);
        services.AddPortalIdentity(config, withValidator: true);
        services.AddAutoDevActorDirectory(config);
        services.AddAutoDevTokenSigner(config, SignerOptions.KeySection, KeyPurpose.ActorToken);
        services.TryAddSingleton<ChatClickVerifier>();
        services.TryAddSingleton<RejectionTracker>();
        services.TryAddSingleton<ActorTokenMinter>();

        if (production)
        {
            var signer = new SignerOptions();
            config.GetSection(SignerOptions.Section).Bind(signer);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
            {
                o.Authority = signer.CallerAuthority;
                o.Audience = signer.CallerAudience;
                o.MapInboundClaims = false;
            });
            // TODO(spec §3.2): mTLS between edge pods (service mesh) is not set up; managed-identity tokens are the caller check.
            services.AddAuthorization(o => o.AddPolicy(EdgeCallerPolicy, p => p.RequireAuthenticatedUser()
                .RequireAssertion(ctx => IsAllowedCaller(ctx.User, signer.AllowedCallerAppIds))));
        }
        return services;
    }

    /// <summary>Maps the signer API. Production requires <see cref="EdgeCallerPolicy"/>; <c>/v1/keys</c> exists only in Local mode.</summary>
    public static IEndpointRouteBuilder MapApprovalSigner(this IEndpointRouteBuilder endpoints)
    {
        IConfiguration config = endpoints.ServiceProvider.GetRequiredService<IConfiguration>();
        bool production = EdgeMode.IsProduction(config);
        RouteGroupBuilder api = endpoints.MapGroup("/v1");
        if (production) api.RequireAuthorization(EdgeCallerPolicy);

        api.MapPost("/actor-tokens/chat", async (ChatMintRequest request, ActorTokenMinter minter, CancellationToken ct) =>
            ToResult(await minter.MintForChatAsync(request, ct)));
        api.MapPost("/actor-tokens/portal", async (PortalMintRequest request, ActorTokenMinter minter, CancellationToken ct) =>
            ToResult(await minter.MintForPortalAsync(request, ct)));

        if (!production)
        {
            // Local mode: workers' GetTrustedKeys can fetch the generated key. In Production the public keys are published
            // through the trusted-key store read by GetTrustedKeys (G2), not served here.
            api.MapGet("/keys", ([FromKeyedServices(KeyPurpose.ActorToken)] ITokenSigner signer, TimeProvider time) =>
            {
                if (signer is not EcdsaTokenSigner local) return Results.NotFound();
                DateTimeOffset now = time.GetUtcNow();
                return Results.Ok(new TrustedKeys([local.ToTrustedKey(now.AddHours(-1), now.AddDays(1))]));
            });
        }
        return endpoints;
    }

    private static IResult ToResult(MintResponse response) =>
        response.Token is not null ? Results.Ok(response) : Results.Json(response, statusCode: StatusCodes.Status403Forbidden);

    private static bool IsAllowedCaller(System.Security.Claims.ClaimsPrincipal user, IReadOnlyList<string> allowed)
    {
        string? caller = user.FindFirst("azp")?.Value ?? user.FindFirst("appid")?.Value;
        return caller is not null && allowed.Contains(caller, StringComparer.OrdinalIgnoreCase);
    }
}
