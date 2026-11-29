using System.Security.Cryptography;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>
/// An in-process ECDSA P-256 signer for Local mode and tests. Keys are generated at runtime (<see cref="Generate"/>) or
/// loaded from a key the Local AppHost generated fresh for this run (<see cref="FromPkcs8"/>), and never persisted.
/// Production uses a Key Vault or Managed HSM signer behind <see cref="ITokenSigner"/>.
/// </summary>
public sealed class EcdsaTokenSigner : ITokenSigner, IDisposable
{
    private readonly ECDsa _key;

    private EcdsaTokenSigner(ECDsa key, string keyId, KeyPurpose purpose)
    {
        _key = key;
        KeyId = keyId;
        Purpose = purpose;
    }

    /// <inheritdoc />
    public string KeyId { get; }

    /// <inheritdoc />
    public KeyPurpose Purpose { get; }

    /// <summary>Base64 DER SubjectPublicKeyInfo of the public key.</summary>
    public string PublicKeySpki => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    /// <summary>Generates a fresh P-256 key.</summary>
    public static EcdsaTokenSigner Generate(string keyId, KeyPurpose purpose) =>
        new(ECDsa.Create(ECCurve.NamedCurves.nistP256), keyId, purpose);

    /// <summary>
    /// Loads a P-256 private key from base64 PKCS#8 (unencrypted <c>PrivateKeyInfo</c>), so every Local process of one run
    /// signs with the same key and the others can trust its public half. Never use it for production keys, which stay in
    /// Key Vault.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not base64 PKCS#8 of a P-256 key.</exception>
    public static EcdsaTokenSigner FromPkcs8(string keyId, KeyPurpose purpose, string pkcs8Base64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyId);
        var key = ECDsa.Create();
        try
        {
            key.ImportPkcs8PrivateKey(Convert.FromBase64String(pkcs8Base64), out _);
        }
        catch (Exception e) when (e is FormatException or CryptographicException)
        {
            key.Dispose();
            throw new ArgumentException("The key is not base64 PKCS#8", nameof(pkcs8Base64));
        }
        if (key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        {
            key.Dispose();
            throw new ArgumentException("The key is not a P-256 key", nameof(pkcs8Base64));
        }
        return new EcdsaTokenSigner(key, keyId, purpose);
    }

    /// <summary>The public half as a <see cref="TrustedKey"/>.</summary>
    public TrustedKey ToTrustedKey(DateTimeOffset notBefore, DateTimeOffset notAfter) =>
        new(KeyId, Purpose, PublicKeySpki, notBefore, notAfter);

    /// <inheritdoc />
    public ValueTask<byte[]> SignAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(_key.SignData(data.Span, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

    /// <inheritdoc />
    public void Dispose() => _key.Dispose();
}
