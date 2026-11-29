using Azure.Security.KeyVault.Keys.Cryptography;

namespace AutoDev.GitHubApps;

/// <summary>Signs App JWTs with Key Vault <c>CryptographyClient.SignData</c> on a non-exportable RSA key (spec Sections 3.1 and 8.6).</summary>
public sealed class KeyVaultGitHubAppJwtSigner(CryptographyClient client) : IGitHubAppJwtSigner
{
    /// <inheritdoc />
    public async Task<byte[]> SignRs256Async(byte[] data, CancellationToken cancellationToken = default)
    {
        // VERIFY(spec §11.2): CryptographyClient.SignDataAsync(RS256) on Azure.Security.KeyVault.Keys 4.10.2 hashes locally and
        // returns the raw PKCS#1 v1.5 signature that GitHub accepts; confirm against a staging App before build.
        SignResult result = await client.SignDataAsync(SignatureAlgorithm.RS256, data, cancellationToken).ConfigureAwait(false);
        return result.Signature;
    }
}
