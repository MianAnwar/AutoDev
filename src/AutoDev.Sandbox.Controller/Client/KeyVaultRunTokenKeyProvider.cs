using Azure.Security.KeyVault.Secrets;

namespace AutoDev.Sandbox.Controller.Client;

/// <summary>
/// Production: the run-token key from Key Vault (secret, base64), read with the workload identity and cached for 30
/// minutes so a rotation reaches every replica. The agent runners and verify runners read the same secret.
/// </summary>
public sealed class KeyVaultRunTokenKeyProvider(SecretClient secrets, string secretName, TimeProvider time) : IRunTokenKeyProvider
{
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromMinutes(30);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (byte[] Key, DateTimeOffset LoadedAt)? _cached;

    /// <inheritdoc />
    public async ValueTask<byte[]> GetKeyAsync(CancellationToken cancellationToken)
    {
        if (_cached is { } hit && time.GetUtcNow() - hit.LoadedAt < CacheLifetime) return hit.Key;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_cached is { } again && time.GetUtcNow() - again.LoadedAt < CacheLifetime) return again.Key;
            // TODO(spec §3.1): key rotation overlap: during a rotation a runner may still hold the previous key; accept both.
            KeyVaultSecret secret = await secrets.GetSecretAsync(secretName, cancellationToken: cancellationToken);
            byte[] key = Convert.FromBase64String(secret.Value);
            if (key.Length < 32) throw new InvalidOperationException("The run-token key must be at least 32 bytes");
            _cached = (key, time.GetUtcNow());
            return key;
        }
        finally
        {
            _gate.Release();
        }
    }
}
