namespace AutoDev.Agents;

/// <summary>Options bound from <c>AutoDev:Agents</c>.</summary>
public sealed class AgentOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Agents";

    /// <summary>
    /// Base64 key (at least 32 bytes) the runner and the sandbox controller derive per-run <c>sandboxd</c> tokens from.
    /// Production binds it from Key Vault through configuration; Local mode from user-secrets or the environment.
    /// </summary>
    public string RunTokenKeyBase64 { get; set; } = "";

    /// <summary><c>Grpc</c> (real <c>sandboxd</c> pods) or <c>InMemory</c> (Local mode only).</summary>
    public string Sandbox { get; set; } = "InMemory";

    /// <summary>
    /// Base address of the sandbox controller's internal attempt API (<c>SandboxAttemptApi</c>), which a retried
    /// attempt calls to re-acquire its sandbox. Required with <c>Grpc</c>; <c>https</c> in Production (mTLS).
    /// </summary>
    public string? SandboxControllerEndpoint { get; set; }

    /// <summary>Client certificate (PEM) for mTLS to <c>sandboxd</c> and the sandbox controller.</summary>
    public string? ClientCertificatePemPath { get; set; }

    /// <summary>Client key (PEM) for mTLS to <c>sandboxd</c> and the sandbox controller.</summary>
    public string? ClientKeyPemPath { get; set; }

    /// <summary>Tool profile A (strict custom tools). Profile B (Section 5.6) is selected only if the eligibility test fails.</summary>
    public string ToolProfile { get; set; } = "A";

    /// <summary>The decoded run-token key.</summary>
    public byte[] RunTokenKey() => Convert.FromBase64String(RunTokenKeyBase64);
}
