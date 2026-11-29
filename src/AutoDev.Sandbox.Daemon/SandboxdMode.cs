namespace AutoDev.Sandbox.Daemon;

/// <summary>
/// <c>AutoDev:Mode</c> as <c>sandboxd</c> sees it: Local serves plain HTTP/2 without mTLS for development and tests;
/// anything else requires mTLS (spec Section 3.2 Z4).
/// </summary>
/// <param name="IsLocal">True only when <c>AutoDev:Mode</c> is exactly <c>Local</c>.</param>
public sealed record SandboxdMode(bool IsLocal)
{
    /// <summary>Reads <c>AutoDev:Mode</c>; a missing value means Production, so mTLS is never off by accident.</summary>
    public static SandboxdMode From(string? mode) => new(string.Equals(mode, "Local", StringComparison.OrdinalIgnoreCase));
}
