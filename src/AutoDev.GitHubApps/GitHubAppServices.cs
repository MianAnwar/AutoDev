using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Keys.Cryptography;

namespace AutoDev.GitHubApps;

/// <summary>
/// Builds the signer, token provider and client factory of one GitHub App (spec Section 8.6). Callers pass the App of their
/// own role, bound from their own configuration section; nothing here reads configuration or registers a shared App.
/// </summary>
public static class GitHubAppServices
{
    /// <summary>
    /// The client factory for <paramref name="app"/>. Production signs with the Key Vault key and refuses a PEM; Local
    /// uses the PEM from user-secrets.
    /// </summary>
    public static GitHubClientFactory CreateFactory(GitHubAppOptions app, bool production, Func<HttpMessageHandler> handlers, TimeProvider time,
        TokenCredential? credential = null) =>
        new(app, CreateTokenProvider(app, production, handlers, time, credential), handlers);

    /// <summary>
    /// The installation-token provider for <paramref name="app"/>, for callers that need a raw token rather than an Octokit
    /// client (for example a <c>contents: read</c> clone token in <c>repo-fetcher</c>, Section 3.1).
    /// </summary>
    public static InstallationTokenProvider CreateTokenProvider(GitHubAppOptions app, bool production, Func<HttpMessageHandler> handlers, TimeProvider time,
        TokenCredential? credential = null)
    {
        IGitHubAppJwtSigner signer = production
            ? new KeyVaultGitHubAppJwtSigner(new CryptographyClient(app.SigningKeyId ?? throw new InvalidOperationException("GitHub App SigningKeyId is required"),
                credential ?? new DefaultAzureCredential()))
            : new PemGitHubAppJwtSigner(app.PrivateKeyPem ?? throw new InvalidOperationException("GitHub App PrivateKeyPem is required in Local mode"));
        return new InstallationTokenProvider(app, signer, handlers, time);
    }

    /// <summary>Validation shared by every App binding: Production needs the Key Vault key, installations and no PEM.</summary>
    public static bool IsValid(GitHubAppOptions app, bool production) =>
        !string.IsNullOrWhiteSpace(app.ClientId) && app.Installations.Count > 0
        && (production ? app.SigningKeyId is not null && app.PrivateKeyPem is null : !string.IsNullOrWhiteSpace(app.PrivateKeyPem));
}
