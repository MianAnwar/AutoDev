using AutoDev.Contracts.Model;
using AutoDev.Data;
using AutoDev.Edge.Security;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Signing;
using AutoDev.Edge.Security.Temporal;
using AutoDev.Edge.Security.Verification;
using AutoDev.Observability;
using AutoDev.Portal.Actions;
using AutoDev.Portal.Components;
using AutoDev.Portal.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AutoDev.Portal;

/// <summary>
/// <c>autodev-portal</c> (spec Sections 3.1, 3.2 and 8.5): a Blazor Web App with interactive server components. Entra OIDC with
/// a Conditional Access step-up in Production (guest accounts refused at sign-in); a clearly labeled development sign-in in
/// Local mode. CSP, antiforgery on every form, security-sensitive cases limited by <see cref="CaseAccess"/>, and model text
/// only ever rendered as encoded plain text.
/// </summary>
public static class PortalApp
{
    /// <summary>Builds the host; <paramref name="configure"/> runs after registration, so tests can replace services (configuration comes from <paramref name="args"/>).</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        builder.AddAutoDevObservability("autodev-portal");
        builder.Services.AddAutoDevData(builder.Configuration);
        builder.Services.AddAutoDevPortal(builder.Configuration);
        configure?.Invoke(builder);

        WebApplication app = builder.Build();
        app.UseAutoDevSecurityHeaders();
        if (EdgeMode.IsProduction(builder.Configuration)) app.UseHsts();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();
        app.MapStaticAssets();
        app.MapAutoDevHealth();
        app.MapPortalActions();
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode().RequireAuthorization();
        return app;
    }

    /// <summary>Registers the portal: components, authentication, the signer and Temporal clients, and the actions.</summary>
    public static IServiceCollection AddAutoDevPortal(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<PortalOptions>().Bind(config.GetSection(PortalOptions.Section))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Tenant), "AutoDev:Portal:Tenant is required")
            .Validate(o => !production || !string.IsNullOrEmpty(o.ActorHashKey), "AutoDev:Portal:ActorHashKey is required in Production")
            .ValidateOnStart();
        services.AddPortalIdentity(config, withValidator: false);
        services.AddApprovalSignerClient(config);
        services.AddAutoDevTemporalClient(config);
        services.AddInboxWriter();
        services.AddAutoDevTokenSigner(config, PortalOptions.KillSwitchKeySection, KeyPurpose.KillSwitch);
        services.TryAddSingleton<PortalCommands>();
        services.TryAddSingleton<CaseAccessGuard>();
        services.AddHostedService<ResumeAssertionPurger>();
        if (production) services.TryAddSingleton<ITrustedKeySource, UnbuiltTrustedKeySource>();
        else if (config.GetSection($"{LocalSigningKeys.Section}:{KeyPurpose.ActorToken}").Exists()) services.TryAddSingleton<ITrustedKeySource, LocalKeysTrustedKeySource>();
        else services.TryAddSingleton<ITrustedKeySource>(sp => new SignerTrustedKeySource(sp.GetRequiredService<IApprovalSignerClient>()));

        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddCascadingAuthenticationState();
        services.AddAuthorizationBuilder()
            .AddPolicy(PortalClaims.OperatorsPolicy, p => p.RequireAuthenticatedUser().RequireClaim(PortalClaims.Roles, PortalClaims.OperatorRoles));
        if (production) AddEntraSignIn(services, config);
        else services.AddAuthentication(DevAuthenticationHandler.SchemeName).AddScheme<AuthenticationSchemeOptions, DevAuthenticationHandler>(DevAuthenticationHandler.SchemeName, null);
        return services;
    }

    private static void AddEntraSignIn(IServiceCollection services, IConfiguration config)
    {
        var oidc = new PortalIdentityOptions();
        config.GetSection(PortalIdentityOptions.Section).Bind(oidc);
        services.AddAuthentication(o =>
            {
                o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                o.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
            })
            .AddCookie(o =>
            {
                o.Cookie.HttpOnly = true;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.ExpireTimeSpan = TimeSpan.FromHours(8);
            })
            .AddOpenIdConnect(o =>
            {
                o.Authority = oidc.Authority;
                o.ClientId = oidc.ClientId;
                o.ClientSecret = oidc.ClientSecret;
                o.ResponseType = "code";
                o.SaveTokens = true; // the ID token is forwarded to the approval signer
                o.MapInboundClaims = false;
                o.TokenValidationParameters.NameClaimType = PortalClaims.Name;
                o.TokenValidationParameters.RoleClaimType = PortalClaims.Roles;
                // Step-up (spec Section 8.4): a fresh MFA sign-in satisfying the gate's Conditional Access authentication context.
                o.Events.OnRedirectToIdentityProvider = context => PortalSignIn.OnRedirectToIdentityProvider(context, oidc.StepUpAuthContext);
                // Guests are ineligible (spec Section 8.5): no portal session for them.
                o.Events.OnTokenValidated = PortalSignIn.OnTokenValidated;
            });
    }
}
