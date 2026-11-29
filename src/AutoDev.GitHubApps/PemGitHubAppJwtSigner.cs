using System.Security.Cryptography;

namespace AutoDev.GitHubApps;

/// <summary>Local-mode JWT signer over a PEM private key from user-secrets (spec Section 8.6 fallback). Never used in Production.</summary>
public sealed class PemGitHubAppJwtSigner : IGitHubAppJwtSigner, IDisposable
{
    private readonly RSA _key = RSA.Create();

    /// <summary>Imports <paramref name="privateKeyPem"/> (PKCS#1 or PKCS#8).</summary>
    public PemGitHubAppJwtSigner(string privateKeyPem) => _key.ImportFromPem(privateKeyPem);

    /// <inheritdoc />
    public Task<byte[]> SignRs256Async(byte[] data, CancellationToken cancellationToken = default) =>
        Task.FromResult(_key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));

    /// <inheritdoc />
    public void Dispose() => _key.Dispose();
}
