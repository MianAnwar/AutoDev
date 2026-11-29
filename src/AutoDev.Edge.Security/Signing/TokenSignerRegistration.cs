using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Keys.Cryptography;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoDev.Edge.Security.Signing;

/// <summary>Settings of one signing key: <c>{section}:KeyId</c> (the published <c>kid</c>) and <c>{section}:KeyUri</c> (Key Vault).</summary>
public sealed class SigningKeyOptions
{
    /// <summary>The key ID published in <see cref="TrustedKeys"/>.</summary>
    public string? KeyId { get; set; }

    /// <summary>The versioned Key Vault or Managed HSM key URI (Production).</summary>
    public Uri? KeyUri { get; set; }
}

/// <summary>Registers an <see cref="ITokenSigner"/> keyed by its <see cref="KeyPurpose"/>.</summary>
public static class TokenSignerRegistration
{
    /// <summary>
    /// Production: a <see cref="KeyVaultTokenSigner"/> over <c>{section}:KeyUri</c> with the workload identity; start-up fails
    /// without the settings, or when <see cref="LocalSigningKeys.Section"/> holds a private key. Local: an in-process
    /// <see cref="EcdsaTokenSigner"/> with the run's shared key from <c>AutoDev:LocalKeys:{purpose}</c> when the AppHost
    /// provides it, so other processes can trust its public half; otherwise a key generated at start-up (never persisted).
    /// Resolve it with <c>[FromKeyedServices(KeyPurpose.X)] ITokenSigner</c>.
    /// </summary>
    public static IServiceCollection AddAutoDevTokenSigner(this IServiceCollection services, IConfiguration config, string section, KeyPurpose purpose)
    {
        var options = new SigningKeyOptions();
        config.GetSection(section).Bind(options);
        if (EdgeMode.IsProduction(config))
        {
            if (string.IsNullOrWhiteSpace(options.KeyId) || options.KeyUri is null)
                throw new InvalidOperationException($"{section}:KeyId and {section}:KeyUri are required in Production");
            if (LocalSigningKeys.HasPrivateKeys(config))
                throw new InvalidOperationException($"{LocalSigningKeys.Section} private keys are not allowed in Production");
            services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
            services.AddKeyedSingleton<ITokenSigner>(purpose, (sp, _) =>
                new KeyVaultTokenSigner(new CryptographyClient(options.KeyUri, sp.GetRequiredService<TokenCredential>()), options.KeyId, purpose));
        }
        else
        {
            EcdsaTokenSigner? shared = LocalSigningKeys.TryCreateSigner(config, purpose);
            string keyId = options.KeyId ?? $"local-{purpose.ToString().ToLowerInvariant()}";
            services.AddKeyedSingleton<ITokenSigner>(purpose, (_, _) => shared ?? EcdsaTokenSigner.Generate(keyId, purpose));
        }
        return services;
    }
}
