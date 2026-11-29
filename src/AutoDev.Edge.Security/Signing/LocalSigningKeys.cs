using System.Security.Cryptography;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Microsoft.Extensions.Configuration;

namespace AutoDev.Edge.Security.Signing;

/// <summary>One purpose's entry under <see cref="LocalSigningKeys.Section"/>.</summary>
public sealed class LocalKeyOptions
{
    /// <summary>The published <c>kid</c>; defaults to <c>local-{purpose}</c>, for example <c>local-actortoken</c>.</summary>
    public string? KeyId { get; set; }

    /// <summary>Base64 unencrypted PKCS#8 of the P-256 private key. Only the process that signs with this purpose needs it.</summary>
    public string? Pkcs8 { get; set; }

    /// <summary>Base64 DER SubjectPublicKeyInfo of the public key. Derived from <see cref="Pkcs8"/> when that is set.</summary>
    public string? PublicKeySpki { get; set; }
}

/// <summary>
/// Local-mode signing keys shared by every process of one run (spec Sections 3.2, 4.6 and 8.5). The Local AppHost generates
/// a fresh P-256 key per <see cref="KeyPurpose"/> for each run, never commits it, and passes this one section to every process:
/// <code>
/// AutoDev:LocalKeys:{Purpose}:KeyId          optional kid (default local-{purpose})
/// AutoDev:LocalKeys:{Purpose}:Pkcs8          base64 PKCS#8 private key, for the process that signs with {Purpose}
/// AutoDev:LocalKeys:{Purpose}:PublicKeySpki  base64 SPKI public key, for every process that only verifies
/// </code>
/// <c>{Purpose}</c> is a <see cref="KeyPurpose"/> name: <c>ActorToken</c> (approval signer), <c>SignalEnvelope</c>
/// (dispatcher), <c>KillSwitch</c> (portal) and <c>LeaseSignal</c> (integrations workers). A signing process builds its
/// signer with <see cref="TryCreateSigner"/>; verifiers (the workers' <c>GetTrustedKeys</c>, the portal's resume pre-check)
/// read <see cref="PublicKeys"/>. Production never reads this section and refuses private keys in it: its keys are
/// non-exportable Key Vault keys.
/// </summary>
public static class LocalSigningKeys
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:LocalKeys";

    /// <summary>The signer for <paramref name="purpose"/> when its private key is configured; null otherwise.</summary>
    /// <exception cref="ArgumentException">The configured key is not base64 PKCS#8 of a P-256 key.</exception>
    public static EcdsaTokenSigner? TryCreateSigner(IConfiguration config, KeyPurpose purpose) =>
        Read(config, purpose) is { Pkcs8: { Length: > 0 } pkcs8 } key ? EcdsaTokenSigner.FromPkcs8(KeyIdOf(key, purpose), purpose, pkcs8) : null;

    /// <summary>True when any purpose has a private key configured (refused in Production).</summary>
    public static bool HasPrivateKeys(IConfiguration config) =>
        Enum.GetValues<KeyPurpose>().Any(p => !string.IsNullOrEmpty(Read(config, p)?.Pkcs8));

    /// <summary>The public halves of every configured purpose, valid from <paramref name="notBefore"/> to <paramref name="notAfter"/>.</summary>
    /// <exception cref="InvalidOperationException">A public key is not P-256 SPKI, or does not match the private key beside it.</exception>
    public static IReadOnlyList<TrustedKey> PublicKeys(IConfiguration config, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        var keys = new List<TrustedKey>();
        foreach (KeyPurpose purpose in Enum.GetValues<KeyPurpose>())
        {
            if (Read(config, purpose) is not { } key) continue;
            string? spki = key.PublicKeySpki;
            using (EcdsaTokenSigner? signer = TryCreateSigner(config, purpose))
            {
                if (signer is not null && spki is not null && spki != signer.PublicKeySpki)
                    throw new InvalidOperationException($"{Section}:{purpose}:PublicKeySpki does not match its Pkcs8");
                spki = signer?.PublicKeySpki ?? spki;
            }
            if (string.IsNullOrEmpty(spki)) continue;
            if (!IsP256(spki)) throw new InvalidOperationException($"{Section}:{purpose}:PublicKeySpki is not a base64 P-256 public key");
            keys.Add(new TrustedKey(KeyIdOf(key, purpose), purpose, spki, notBefore, notAfter));
        }
        return keys;
    }

    private static LocalKeyOptions? Read(IConfiguration config, KeyPurpose purpose)
    {
        IConfigurationSection section = config.GetSection($"{Section}:{purpose}");
        return section.Exists() ? section.Get<LocalKeyOptions>() : null;
    }

    private static string KeyIdOf(LocalKeyOptions key, KeyPurpose purpose) =>
        string.IsNullOrWhiteSpace(key.KeyId) ? $"local-{purpose.ToString().ToLowerInvariant()}" : key.KeyId;

    private static bool IsP256(string spki)
    {
        using var key = ECDsa.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(spki), out _);
            return key.ExportParameters(false).Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value;
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            return false;
        }
    }
}
