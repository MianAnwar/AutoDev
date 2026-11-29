using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Client;

/// <summary>
/// Local mode only: the run-token key from <c>AutoDev:Sandbox:RunTokenKey</c> (base64), set through user-secrets or an
/// environment variable, never appsettings.
/// </summary>
public sealed class ConfigurationRunTokenKeyProvider(IOptions<SandboxOptions> options) : IRunTokenKeyProvider
{
    /// <inheritdoc />
    public ValueTask<byte[]> GetKeyAsync(CancellationToken cancellationToken)
    {
        string encoded = options.Value.RunTokenKey ?? throw new InvalidOperationException("AutoDev:Sandbox:RunTokenKey is not set (user-secrets or environment)");
        byte[] key = Convert.FromBase64String(encoded);
        return key.Length >= 32 ? ValueTask.FromResult(key) : throw new InvalidOperationException("AutoDev:Sandbox:RunTokenKey must be at least 32 bytes");
    }
}
