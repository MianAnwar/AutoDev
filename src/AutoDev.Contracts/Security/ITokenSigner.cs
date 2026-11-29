using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>
/// Signs data with ES256 (ECDSA P-256 over SHA-256) and returns the IEEE P1363 <c>r||s</c> signature (64 bytes), the
/// JWS format. Production signers wrap Key Vault <c>CryptographyClient.SignData(ES256, ...)</c> on a non-exportable
/// key; <see cref="EcdsaTokenSigner"/> is the local and test signer.
/// </summary>
public interface ITokenSigner
{
    /// <summary>The key ID published in <see cref="TrustedKeys"/>.</summary>
    string KeyId { get; }

    /// <summary>What this key may sign.</summary>
    KeyPurpose Purpose { get; }

    /// <summary>Signs <paramref name="data"/>.</summary>
    ValueTask<byte[]> SignAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);
}
