namespace AutoDev.GitHubApps;

/// <summary>Signs the App JWT signing input with RS256 (spec Section 8.6: a non-exportable Key Vault key).</summary>
public interface IGitHubAppJwtSigner
{
    /// <summary>Returns the PKCS#1 v1.5 SHA-256 signature of <paramref name="data"/>.</summary>
    Task<byte[]> SignRs256Async(byte[] data, CancellationToken cancellationToken = default);
}
