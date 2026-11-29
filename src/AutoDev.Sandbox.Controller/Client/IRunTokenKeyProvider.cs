namespace AutoDev.Sandbox.Controller.Client;

/// <summary>
/// The shared key <c>K_run</c> from which the controller and the runners derive per-run <c>sandboxd</c> tokens
/// (<c>SandboxRunTokens</c>; spec Sections 3.1 and 5.3), so no token ever enters Temporal history.
/// </summary>
public interface IRunTokenKeyProvider
{
    /// <summary>The key (at least 32 bytes).</summary>
    ValueTask<byte[]> GetKeyAsync(CancellationToken cancellationToken);
}
