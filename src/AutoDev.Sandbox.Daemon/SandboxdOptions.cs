namespace AutoDev.Sandbox.Daemon;

/// <summary>
/// <c>sandboxd</c> settings, bound from <c>AutoDev:Sandboxd</c> (spec Sections 3.1 and 3.2 Z4). The pod holds no
/// credentials, so nothing here is secret: the TLS key is the pod's own workload certificate.
/// </summary>
public sealed class SandboxdOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Sandboxd";

    /// <summary>The pod name (downward API). <c>Bind</c> and every call must name it.</summary>
    public string SandboxId { get; set; } = "";

    /// <summary>The only writable tree for tools (an <c>emptyDir</c> on a read-only root filesystem).</summary>
    public string WorkspaceRoot { get; set; } = "/workspace";

    /// <summary>Where the controller streams git bundles before <c>Materialize</c>.</summary>
    public string InboxRoot { get; set; } = "/sandbox/inbox";

    /// <summary>Scratch space: temporary git indexes, TRX files and the empty <c>HOME</c>.</summary>
    public string ScratchRoot { get; set; } = "/tmp/sandboxd";

    /// <summary>The gRPC port; 0 picks a free port (tests).</summary>
    public int Port { get; set; } = 8443;

    /// <summary>Local mode only: the plain-HTTP/2 listen address (loopback by default; <c>0.0.0.0</c> in a local container).</summary>
    public string LocalListenAddress { get; set; } = "127.0.0.1";

    /// <summary>
    /// Absolute paths of the allowlisted executables by <c>argv[0]</c>. PATH is never searched, so a binary planted in
    /// the workspace cannot shadow one of these.
    /// </summary>
    public Dictionary<string, string> ToolPaths { get; set; } = new(StringComparer.Ordinal)
    {
        ["dotnet"] = "/usr/share/dotnet/dotnet",
        ["git"] = "/usr/bin/git",
        ["rg"] = "/usr/bin/rg",
        ["ls"] = "/bin/ls",
        ["cat"] = "/bin/cat",
        ["head"] = "/usr/bin/head",
        ["tail"] = "/usr/bin/tail",
        ["wc"] = "/usr/bin/wc",
    };

    /// <summary><c>NUGET_PACKAGES</c>: the pre-restored package folder (inside the workspace volume).</summary>
    public string? NuGetPackagesRoot { get; set; }

    /// <summary>A NuGet.config that points only at the read-only mirror, passed to <c>dotnet restore --configfile</c>.</summary>
    public string? RestoreConfigFile { get; set; }

    /// <summary>
    /// <c>host:port</c> of the NuGet mirror. <c>Status.egress_locked</c> is true only when a TCP connect to it fails, so
    /// the controller can confirm the deny-all lock took effect (spec Section 11.6).
    /// </summary>
    public string? EgressProbe { get; set; }

    /// <summary>The solution or project to build and test, relative to the workspace; empty lets <c>dotnet</c> pick.</summary>
    public string? BuildTarget { get; set; }

    /// <summary>mTLS settings; required unless <c>AutoDev:Mode</c> is Local.</summary>
    public SandboxdTlsOptions Tls { get; set; } = new();
}

/// <summary>
/// mTLS for <c>sandboxd</c> (spec Section 3.2 Z4: ingress only from the leasing runner, mTLS plus a per-run token).
/// </summary>
public sealed class SandboxdTlsOptions
{
    /// <summary>PEM server certificate.</summary>
    public string? CertificatePath { get; set; }

    /// <summary>PEM private key of the server certificate.</summary>
    public string? KeyPath { get; set; }

    /// <summary>PEM bundle of the CA that issues controller and runner client certificates.</summary>
    public string? ClientCaPath { get; set; }

    /// <summary>URI SANs of the sandbox controller (allowed to call Bind, Materialize, ApplyPatch and Restore).</summary>
    public List<string> ControllerIdentities { get; set; } = [];

    /// <summary>URI SANs of the agent-runner and verify-runner deployments (tool calls only).</summary>
    public List<string> RunnerIdentities { get; set; } = [];
}
