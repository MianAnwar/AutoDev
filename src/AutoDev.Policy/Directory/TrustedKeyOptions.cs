using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Policy.Directory;

/// <summary>One trusted public key bound from configuration (<c>AutoDev:Policy:TrustedKeys</c>); public keys are not secrets.</summary>
public sealed class TrustedKeyOptions
{
    public string KeyId { get; set; } = "";

    public KeyPurpose Purpose { get; set; }

    /// <summary>Base64 DER SubjectPublicKeyInfo.</summary>
    public string PublicKeySpki { get; set; } = "";

    public DateTimeOffset NotBefore { get; set; }

    public DateTimeOffset NotAfter { get; set; }

    /// <summary>The contract form.</summary>
    public TrustedKey ToKey() => new(KeyId, Purpose, PublicKeySpki, NotBefore, NotAfter);
}
