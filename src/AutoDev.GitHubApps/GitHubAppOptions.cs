namespace AutoDev.GitHubApps;

/// <summary>
/// One GitHub App (spec Section 8.6). Configuration names the App per role, and each consumer binds only its own section:
/// the Writer App from <c>AutoDev:GitHubWriter:App</c>, the read-only App of the integrations pool from
/// <c>AutoDev:GitHubReader:App</c>. There is no shared App section, so a reader-only pool never loads the Writer App key.
/// Secrets are never in configuration: the private key is a non-exportable Key Vault key, or (Local only) a PEM read from
/// user-secrets.
/// </summary>
public sealed class GitHubAppOptions
{
    /// <summary>The App's client ID, used as the JWT <c>iss</c> claim.</summary>
    public string ClientId { get; set; } = "";

    /// <summary>
    /// Every request goes to this base address: <c>autodev-github-proxy</c> in production (Section 3.1), the GitHub API
    /// directly only in Local mode.
    /// </summary>
    public Uri BaseAddress { get; set; } = new("https://api.github.com/");

    /// <summary>The Key Vault key that signs the App JWT (RS256, non-exportable), for example <c>https://kv-autodev-gh.vault.azure.net/keys/writer-app</c>.</summary>
    public Uri? SigningKeyId { get; set; }

    /// <summary>Local fallback: the App private key in PEM form, from user-secrets or an environment variable. Refused in Production.</summary>
    public string? PrivateKeyPem { get; set; }

    /// <summary>Installation ID per account (target org and bot org), for example <c>ssi</c> and <c>ssi-autodev</c>.</summary>
    public Dictionary<string, long> Installations { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
