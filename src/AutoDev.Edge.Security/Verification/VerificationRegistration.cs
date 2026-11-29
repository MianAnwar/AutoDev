using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace AutoDev.Edge.Security.Verification;

/// <summary>DI for the request verifiers shared by ingress, the approval signer and the portal.</summary>
public static class VerificationRegistration
{
    /// <summary>Binds <see cref="SlackOptions"/>; Production requires the signing secret and the app and workspace allowlists.</summary>
    public static IServiceCollection AddSlackVerification(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<SlackOptions>().Bind(config.GetSection(SlackOptions.Section))
            .Validate(o => !production || !string.IsNullOrEmpty(o.SigningSecret), "AutoDev:Slack:SigningSecret is required in Production")
            .Validate(o => !production || (o.AllowedAppIds.Count > 0 && o.AllowedTeamIds.Count + o.AllowedEnterpriseIds.Count > 0),
                "AutoDev:Slack allowlists are required in Production")
            .ValidateOnStart();
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<SlackOptions>>().Value);
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    /// <summary>Binds <see cref="TeamsOptions"/> and registers <see cref="BotFrameworkTokenValidator"/> over the Bot Framework metadata.</summary>
    public static IServiceCollection AddTeamsVerification(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<TeamsOptions>().Bind(config.GetSection(TeamsOptions.Section))
            .Validate(o => !production || (!string.IsNullOrEmpty(o.AppId) && o.AllowedTenantIds.Count > 0),
                "AutoDev:Teams:AppId and AllowedTenantIds are required in Production")
            .ValidateOnStart();
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<TeamsOptions>>().Value);
        services.TryAddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(sp =>
            new ConfigurationManager<OpenIdConnectConfiguration>(sp.GetRequiredService<TeamsOptions>().MetadataUrl,
                new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = true }));
        services.TryAddSingleton(sp => new BotFrameworkTokenValidator(sp.GetRequiredService<IConfigurationManager<OpenIdConnectConfiguration>>(),
            sp.GetRequiredService<TeamsOptions>(), sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    /// <summary>
    /// Binds <see cref="PortalIdentityOptions"/> and, when <paramref name="withValidator"/>, registers
    /// <see cref="PortalTokenValidator"/>: Entra metadata in Production, the development key in Local mode.
    /// </summary>
    public static IServiceCollection AddPortalIdentity(this IServiceCollection services, IConfiguration config, bool withValidator)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<PortalIdentityOptions>().Bind(config.GetSection(PortalIdentityOptions.Section))
            .Validate(o => !production || (!string.IsNullOrEmpty(o.Authority) && !string.IsNullOrEmpty(o.ClientId)),
                "AutoDev:Portal:Oidc:Authority and ClientId are required in Production")
            .Validate(o => !production || string.IsNullOrEmpty(o.LocalDevSigningKey), "The development ID token key must not be set in Production")
            .Validate(o => production || !string.IsNullOrEmpty(o.LocalDevSigningKey), "AutoDev:Portal:Oidc:LocalDevSigningKey (user-secrets) is required in Local mode")
            .ValidateOnStart();
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<PortalIdentityOptions>>().Value);
        services.TryAddSingleton(TimeProvider.System);
        if (!withValidator) return services;

        services.TryAddSingleton<IPortalTokenKeys>(sp =>
        {
            PortalIdentityOptions options = sp.GetRequiredService<PortalIdentityOptions>();
            return production
                ? new EntraPortalTokenKeys(new ConfigurationManager<OpenIdConnectConfiguration>(
                    options.Authority!.TrimEnd('/') + "/.well-known/openid-configuration",
                    new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = true }))
                : new LocalDevPortalTokenKeys(Convert.FromBase64String(options.LocalDevSigningKey!));
        });
        services.TryAddSingleton(sp => new PortalTokenValidator(sp.GetRequiredService<IPortalTokenKeys>(),
            sp.GetRequiredService<PortalIdentityOptions>(), sp.GetRequiredService<TimeProvider>()));
        return services;
    }
}
