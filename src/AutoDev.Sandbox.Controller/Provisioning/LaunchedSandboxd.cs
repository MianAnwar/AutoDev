namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>A running local <c>sandboxd</c>; disposing it stops the process or container.</summary>
public sealed class LaunchedSandboxd(string endpoint, string imageDigest, Func<ValueTask> stop) : IAsyncDisposable
{
    /// <summary>The plain HTTP/2 endpoint (Local mode only).</summary>
    public string Endpoint { get; } = endpoint;

    /// <summary>What runs: the image digest, or a description of the local process.</summary>
    public string ImageDigest { get; } = imageDigest;

    /// <inheritdoc />
    public ValueTask DisposeAsync() => stop();
}
