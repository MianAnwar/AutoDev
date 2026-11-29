using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AutoDev.Edge.Security.Signer;

/// <summary>DI for <see cref="IApprovalSignerClient"/> (ingress and portal only, spec Section 3.1).</summary>
public static class SignerClientRegistration
{
    /// <summary>
    /// Registers the HTTP client. Production sends a managed-identity token for <see cref="SignerClientOptions.Audience"/>;
    /// Local sends none (the signer accepts anonymous callers only in Local mode).
    /// </summary>
    public static IServiceCollection AddApprovalSignerClient(this IServiceCollection services, IConfiguration config)
    {
        bool production = EdgeMode.IsProduction(config);
        services.AddOptions<SignerClientOptions>().Bind(config.GetSection(SignerClientOptions.Section))
            .Validate(o => o.BaseUrl is not null, "AutoDev:ApprovalSigner:Client:BaseUrl is required")
            .Validate(o => !production || !string.IsNullOrEmpty(o.Audience), "AutoDev:ApprovalSigner:Client:Audience is required in Production")
            .ValidateOnStart();
        if (production) services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
        services.AddHttpClient(nameof(HttpApprovalSignerClient), (sp, http) =>
            {
                SignerClientOptions options = sp.GetRequiredService<IOptions<SignerClientOptions>>().Value;
                http.BaseAddress = options.BaseUrl;
                http.Timeout = options.Timeout;
            })
            .AddTypedClient<IApprovalSignerClient>((http, sp) => new HttpApprovalSignerClient(http,
                sp.GetRequiredService<IOptions<SignerClientOptions>>().Value, production ? sp.GetRequiredService<TokenCredential>() : null));
        return services;
    }
}
