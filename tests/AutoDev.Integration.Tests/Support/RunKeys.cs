using System.Security.Cryptography;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Contracts.Temporal;

namespace AutoDev.Integration.Tests.Support;

/// <summary>
/// The keys of one test run, generated in memory and never written to disk, in the shapes the Local AppHost passes to its
/// processes (integration plan C15): the payload codec key, the <c>sandboxd</c> run-token key, the portal's development
/// ID-token key, and one P-256 key per signing purpose in the <c>AutoDev:LocalKeys:{Purpose}</c> shape.
/// </summary>
internal sealed class RunKeys
{
    public const string PayloadKeyId = "e2e";

    private RunKeys()
    {
        PayloadKey = RandomNumberGenerator.GetBytes(32);
        RunTokenKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        PortalDevKey = RandomNumberGenerator.GetBytes(32);
        ActorToken = SigningKey.Generate(KeyPurpose.ActorToken);
        SignalEnvelope = SigningKey.Generate(KeyPurpose.SignalEnvelope);
        KillSwitch = SigningKey.Generate(KeyPurpose.KillSwitch);
    }

    public byte[] PayloadKey { get; }

    public string RunTokenKey { get; }

    public byte[] PortalDevKey { get; }

    /// <summary>The approval signer's key.</summary>
    public SigningKey ActorToken { get; }

    /// <summary>The dispatcher's key.</summary>
    public SigningKey SignalEnvelope { get; }

    /// <summary>The portal's key (trusted by the workflows; this suite never signs with it).</summary>
    public SigningKey KillSwitch { get; }

    /// <summary>The keys every workflow trusts; lease-signal keys are published by the integrations worker itself.</summary>
    public IReadOnlyList<SigningKey> TrustedByWorkflows => [ActorToken, SignalEnvelope, KillSwitch];

    public PayloadKeyRing PayloadRing => new(PayloadKeyId, new Dictionary<string, byte[]> { [PayloadKeyId] = PayloadKey });

    public static RunKeys Generate() => new();
}

/// <summary>A P-256 signing key for one purpose: the private half for its one signer, the public half for verifiers.</summary>
internal sealed record SigningKey(KeyPurpose Purpose, string KeyId, string Pkcs8, string PublicKeySpki)
{
    public static SigningKey Generate(KeyPurpose purpose)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new SigningKey(purpose, $"e2e-{purpose.ToString().ToLowerInvariant()}",
            Convert.ToBase64String(key.ExportPkcs8PrivateKey()), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }

    /// <summary><c>AutoDev:LocalKeys:{Purpose}</c> with the private key, for the process that signs.</summary>
    public IEnumerable<KeyValuePair<string, string?>> PrivateSettings() =>
    [
        new($"AutoDev:LocalKeys:{Purpose}:KeyId", KeyId),
        new($"AutoDev:LocalKeys:{Purpose}:Pkcs8", Pkcs8),
    ];
}
