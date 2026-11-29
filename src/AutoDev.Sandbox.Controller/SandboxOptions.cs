using AutoDev.GitHubApps;

namespace AutoDev.Sandbox.Controller;

/// <summary>
/// Sandbox controller, <c>repo-fetcher</c> and <c>verify-runner</c> settings, bound from <c>AutoDev:Sandbox</c> (spec
/// Sections 3.1, 3.2 Z4, 9.1 and 10.1). Secrets are never configured here in Production: the run-token key comes from Key
/// Vault and the GitHub read token from the Writer App installation.
/// </summary>
public sealed class SandboxOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Sandbox";

    /// <summary><c>Kubernetes</c>, <c>Local</c> or <c>Fake</c>; defaults to Kubernetes in Production and Local otherwise.</summary>
    public string? Provisioner { get; set; }

    /// <summary>The namespace of sandbox pods (tainted Kata node pool).</summary>
    public string Namespace { get; set; } = "autodev-sandbox";

    /// <summary>The <c>sandboxd</c> image, pinned by digest (<c>registry/repo@sha256:...</c>).</summary>
    public string? Image { get; set; }

    /// <summary>Signed, registry-scanned image digests that may run (spec Section 9.1); others fail with <c>ImageNotAllowlisted</c>.</summary>
    public List<string> ImageAllowlist { get; set; } = [];

    /// <summary>The Kata RuntimeClass (AKS Pod Sandboxing).</summary>
    public string RuntimeClassName { get; set; } = "kata-vm-isolation";

    /// <summary>A service account with no RBAC bindings; its token is never mounted.</summary>
    public string ServiceAccountName { get; set; } = "autodev-sandbox";

    /// <summary>Optional pod template YAML (scheduling, resources); isolation settings are always forced by code.</summary>
    public string? PodTemplatePath { get; set; }

    /// <summary>The <c>sandboxd</c> gRPC port.</summary>
    public int SandboxdPort { get; set; } = 8443;

    /// <summary>Single-use pods live at most 2 h (spec Section 3.2 Z4).</summary>
    public TimeSpan MaxLifetime { get; set; } = TimeSpan.FromHours(2);

    /// <summary>The reaper deletes labeled pods at expiry plus this grace (spec Section 10.7: timeout plus 15 min).</summary>
    public TimeSpan ReaperGrace { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How often the TTL reaper runs.</summary>
    public TimeSpan ReaperInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Runs the TTL reaper in this process (one controller deployment should).</summary>
    public bool ReaperEnabled { get; set; } = true;

    /// <summary>How long to wait for a new pod to become ready.</summary>
    public TimeSpan PodReadyTimeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long to wait for <c>Status.egress_locked</c> after the mirror label is removed.</summary>
    public TimeSpan EgressLockTimeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary><c>host:port</c> of the read-only NuGet mirror, probed by <c>sandboxd</c> to confirm the egress lock.</summary>
    public string? MirrorProbe { get; set; }

    /// <summary>No-DNS mode: the mirror's host name and private IP become a <c>hostAliases</c> entry and DNS is disabled.</summary>
    public string? MirrorHostname { get; set; }

    /// <summary>The mirror's private endpoint IP for no-DNS mode.</summary>
    public string? MirrorIp { get; set; }

    /// <summary>cert-manager CSI driver attributes for the pod's server certificate.</summary>
    public Dictionary<string, string> TlsCsiAttributes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>URI SANs of the controller, passed to <c>sandboxd</c> (Bind, Materialize, ApplyPatch, Restore).</summary>
    public List<string> ControllerIdentities { get; set; } = [];

    /// <summary>URI SANs of the agent-runner and verify-runner deployments, passed to <c>sandboxd</c>.</summary>
    public List<string> RunnerIdentities { get; set; } = [];

    /// <summary>
    /// URI SANs of the agent-runner deployments: the only callers of the internal attempt API
    /// (<c>POST /internal/sandboxes/reacquire</c>, spec Section 5.4 Resume).
    /// </summary>
    public List<string> AgentRunnerIdentities { get; set; } = [];

    /// <summary>CA bundle (PEM) that issues the agent-runner client certificates; the attempt API checks the chain against it.</summary>
    public string? RunnerCaPath { get; set; }

    /// <summary>Node selector of the tainted sandbox pool.</summary>
    public Dictionary<string, string> NodeSelector { get; set; } = new(StringComparer.Ordinal) { ["autodev.io/pool"] = "sandbox" };

    /// <summary>CPU per pod (spec Section 10.1: 4 vCPU).</summary>
    public string Cpu { get; set; } = "4";

    /// <summary>Memory per pod (spec Section 10.1: 16 GiB).</summary>
    public string Memory { get; set; } = "16Gi";

    /// <summary>Ephemeral storage per pod; covers the workspace, inbox, packages and scratch volumes (30 GiB of size limits).</summary>
    public string EphemeralStorage { get; set; } = "32Gi";

    /// <summary>A ConfigMap holding a <c>NuGet.config</c> that points only at the read-only mirror (controller-side restore).</summary>
    public string? NuGetConfigMap { get; set; }

    /// <summary>Client certificate (PEM) the controller presents to <c>sandboxd</c>.</summary>
    public string? ClientCertificatePath { get; set; }

    /// <summary>Private key (PEM) of the client certificate.</summary>
    public string? ClientKeyPath { get; set; }

    /// <summary>CA bundle (PEM) that issues <c>sandboxd</c> server certificates.</summary>
    public string? ServerCaPath { get; set; }

    /// <summary>Local mode only: the run-token key as base64 (at least 32 bytes), from user-secrets or the environment.</summary>
    public string? RunTokenKey { get; set; }

    /// <summary>Key Vault holding the shared run-token key (Production).</summary>
    public Uri? RunTokenKeyVaultUri { get; set; }

    /// <summary>The Key Vault secret name of the run-token key.</summary>
    public string RunTokenSecretName { get; set; } = "sandbox-run-token-key";

    /// <summary>The content-addressed bundle cache (a persistent volume of <c>repo-fetcher</c>).</summary>
    public string BundleCacheRoot { get; set; } = "/var/cache/autodev/bundles";

    /// <summary>Bounded history in bundles (spec Section 3.1: <c>--shallow-since=365.days</c>).</summary>
    public int BundleHistoryDays { get; set; } = 365;

    /// <summary>The pinned git binary of <c>repo-fetcher</c>.</summary>
    public string GitPath { get; set; } = "/usr/bin/git";

    /// <summary><c>GitHub</c> or <c>Local</c>; defaults to GitHub in Production and Local otherwise.</summary>
    public string? RepoSource { get; set; }

    /// <summary>Local repo source: <c>owner/name</c> to a local git repository path.</summary>
    public Dictionary<string, string> LocalRepos { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The egress proxy for <c>repo-fetcher</c>'s GitHub traffic.</summary>
    public Uri? GitHubProxy { get; set; }

    /// <summary>
    /// The Writer App as <c>repo-fetcher</c> uses it (spec Section 3.4 D11): bound from <c>AutoDev:Sandbox:GitHubApp</c>, and
    /// every token it mints is narrowed to one repository and <c>contents: read</c>. Its <c>BaseAddress</c> is
    /// <c>autodev-github-proxy</c> in Production.
    /// </summary>
    public GitHubAppOptions GitHubApp { get; set; } = new();

    /// <summary>Local provisioner: <c>Process</c> (dotnet plus the sandboxd assembly) or <c>Docker</c>.</summary>
    public string LocalLauncher { get; set; } = "Process";

    /// <summary>Local provisioner: the built <c>AutoDev.Sandbox.Daemon.dll</c>.</summary>
    public string? SandboxdAssemblyPath { get; set; }

    /// <summary>Local provisioner: the image for the Docker launcher.</summary>
    public string? LocalImage { get; set; }

    /// <summary>Local provisioner: where temp workspaces are created (defaults to the system temp folder).</summary>
    public string? LocalRoot { get; set; }

    /// <summary>
    /// Protected build, test and CI paths restored from the base SHA during verification (spec Sections 5.3 and 9.1).
    /// </summary>
    public List<string> BuildInfrastructurePaths { get; set; } =
    [
        ".github/workflows/**", ".github/actions/**", ".github/dependabot.yml", "CODEOWNERS", ".github/CODEOWNERS",
        "*.props", "*.targets", "NuGet.config", "nuget.config", "global.json", ".config/dotnet-tools.json",
        "*.runsettings", "xunit.runner.json", "build.*", "eng/**", "scripts/ci/**", "Dockerfile*", ".gitattributes",
        ".gitmodules", ".autodev/**",
    ];
}
