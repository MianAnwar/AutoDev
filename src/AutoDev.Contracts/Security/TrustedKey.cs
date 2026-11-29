using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>A trusted ECDSA P-256 public key and what it may verify (spec Sections 4.6 and 8.5).</summary>
/// <param name="PublicKeySpki">Base64 DER SubjectPublicKeyInfo.</param>
public sealed record TrustedKey(string KeyId, KeyPurpose Purpose, string PublicKeySpki, DateTimeOffset NotBefore, DateTimeOffset NotAfter)
{
    /// <summary>True when the key may be used at <paramref name="now"/>.</summary>
    public bool IsValidAt(DateTimeOffset now) => now >= NotBefore && now <= NotAfter;
}
