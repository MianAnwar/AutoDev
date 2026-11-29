using System.Security.Cryptography;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Azure.Security.KeyVault.Keys.Cryptography;

namespace AutoDev.Edge.Security.Signing;

/// <summary>
/// ES256 signing with a non-exportable Key Vault or Managed HSM key through <see cref="CryptographyClient"/> (spec Sections
/// 3.1, 4.6 and 8.5). The approval signer's actor-token key is usable only by its own workload identity; the dispatcher
/// (envelopes) and the portal (kill-switch commands) each have their own key and purpose.
/// VERIFY(spec §11.2): <c>SignDataAsync(ES256)</c> on Managed HSM returns the raw IEEE P1363 <c>r||s</c> signature (64 bytes)
/// that JWS and <c>Es256.Verify</c> expect; a DER signature is rejected here rather than published.
/// </summary>
public sealed class KeyVaultTokenSigner(CryptographyClient client, string keyId, KeyPurpose purpose) : ITokenSigner
{
    /// <inheritdoc />
    public string KeyId => keyId;

    /// <inheritdoc />
    public KeyPurpose Purpose => purpose;

    /// <inheritdoc />
    public async ValueTask<byte[]> SignAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        SignResult result = await client.SignDataAsync(SignatureAlgorithm.ES256, data.ToArray(), cancellationToken).ConfigureAwait(false);
        if (result.Signature.Length != 64) throw new CryptographicException("Key Vault returned an ES256 signature that is not 64-byte r||s");
        return result.Signature;
    }
}
