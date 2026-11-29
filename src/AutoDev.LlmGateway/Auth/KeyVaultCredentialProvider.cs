using System.Collections.Concurrent;
using Azure.Security.KeyVault.Secrets;

namespace AutoDev.LlmGateway.Auth;

/// <summary>
/// The fallback of spec Section 9.1: one API key per workspace in Key Vault (<c>claude-api-key-{workspace}</c>),
/// readable only by the gateway's managed identity and rotated every 30 days with an overlap; cached for 5 minutes so
/// a rotation is picked up without a restart.
/// </summary>
public sealed class KeyVaultCredentialProvider(SecretClient secrets, TimeProvider time) : ICredentialProvider
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<string, (string Value, DateTimeOffset Expires)> _cache = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async ValueTask<(string Header, string Value)?> GetAsync(string workspace, CancellationToken ct)
    {
        DateTimeOffset now = time.GetUtcNow();
        if (_cache.TryGetValue(workspace, out var cached) && cached.Expires > now) return ("x-api-key", cached.Value);
        KeyVaultSecret secret = (await secrets.GetSecretAsync($"claude-api-key-{workspace}", cancellationToken: ct)).Value;
        _cache[workspace] = (secret.Value, now + CacheFor);
        return ("x-api-key", secret.Value);
    }
}
