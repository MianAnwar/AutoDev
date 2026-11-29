using Azure.Security.KeyVault.Keys.Cryptography;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Activities.Integrations.Control;

/// <summary>
/// An <see cref="ITokenSigner"/> over a non-exportable Key Vault P-256 key (spec Sections 3.1 and 4.6): the lease-signal
/// key that signs <c>RepoLeaseGranted</c> and <c>LeaseLost</c>.
/// </summary>
public sealed class KeyVaultEs256Signer(CryptographyClient client, string keyId, KeyPurpose purpose) : ITokenSigner
{
    /// <inheritdoc />
    public string KeyId { get; } = keyId;

    /// <inheritdoc />
    public KeyPurpose Purpose { get; } = purpose;

    /// <inheritdoc />
    public async ValueTask<byte[]> SignAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        // VERIFY(spec §11.2): Key Vault returns ES256 signatures as the 64-byte r||s (IEEE P1363) form that Es256.Verify expects.
        SignResult result = await client.SignDataAsync(SignatureAlgorithm.ES256, data.ToArray(), cancellationToken).ConfigureAwait(false);
        return result.Signature;
    }
}
