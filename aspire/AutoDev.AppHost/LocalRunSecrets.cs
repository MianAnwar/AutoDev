using System.Security.Cryptography;

namespace AutoDev.AppHost;

/// <summary>
/// The keys of one Local run (spec Sections 3.2, 4.6, 8.5 and 11.5; integration plan C15). They are generated in memory each
/// time the AppHost starts, passed to the processes as environment variables, and never written to disk, so no key outlives
/// the run and nothing can be committed. Each process receives only what it uses: a signing key's private half goes to its
/// one signer, the public half to the verifiers. Production never uses any of this: its keys stay in Key Vault.
/// </summary>
public sealed class LocalRunSecrets
{
    /// <summary>The payload codec key ID shared by every Temporal client and worker of the run.</summary>
    public const string PayloadKeyId = "apphost";

    private LocalRunSecrets(DateTimeOffset now)
    {
        StartedAt = now;
        PayloadKey = RandomKey(32);
        RunTokenKey = RandomKey(32);
        PortalDevTokenKey = RandomKey(32);
        ActorToken = LocalSigningKey.Generate("ActorToken");
        SignalEnvelope = LocalSigningKey.Generate("SignalEnvelope");
        KillSwitch = LocalSigningKey.Generate("KillSwitch");
    }

    /// <summary>When the run started; trusted keys are valid from an hour before it.</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>AES-256 key of <c>AutoDevDataConverter</c>, base64: every process must share it to read the others' payloads.</summary>
    public string PayloadKey { get; }

    /// <summary>The <c>sandboxd</c> run-token key, base64, shared by the agent runners and the sandbox controller.</summary>
    public string RunTokenKey { get; }

    /// <summary>The HMAC key of the portal's development ID tokens, base64, shared by the portal and the approval signer.</summary>
    public string PortalDevTokenKey { get; }

    /// <summary>The approval signer's actor-token key.</summary>
    public LocalSigningKey ActorToken { get; }

    /// <summary>The dispatcher's signal-envelope key.</summary>
    public LocalSigningKey SignalEnvelope { get; }

    /// <summary>The portal's kill-switch key.</summary>
    public LocalSigningKey KillSwitch { get; }

    /// <summary>The keys every workflow trusts (lease-signal keys are published by the integrations worker itself).</summary>
    public IReadOnlyList<LocalSigningKey> TrustedByWorkflows => [ActorToken, SignalEnvelope, KillSwitch];

    /// <summary>Fresh keys for a run starting at <paramref name="now"/>.</summary>
    public static LocalRunSecrets Generate(DateTimeOffset now) => new(now);

    private static string RandomKey(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));
}

/// <summary>A P-256 signing key for one <c>KeyPurpose</c>, in the <c>AutoDev:LocalKeys:{Purpose}</c> shape of AutoDev.Edge.Security.</summary>
/// <param name="Purpose">The <c>KeyPurpose</c> name.</param>
/// <param name="KeyId">The published <c>kid</c>.</param>
/// <param name="Pkcs8">Base64 PKCS#8 of the private key, for the signing process only.</param>
/// <param name="PublicKeySpki">Base64 SubjectPublicKeyInfo of the public key, for verifiers.</param>
public sealed record LocalSigningKey(string Purpose, string KeyId, string Pkcs8, string PublicKeySpki)
{
    /// <summary>A new key for <paramref name="purpose"/>.</summary>
    public static LocalSigningKey Generate(string purpose)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new LocalSigningKey(purpose, $"apphost-{purpose.ToLowerInvariant()}",
            Convert.ToBase64String(key.ExportPkcs8PrivateKey()), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }
}
