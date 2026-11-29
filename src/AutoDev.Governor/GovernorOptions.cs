using System.Text;

namespace AutoDev.Governor;

/// <summary>Settings of the Governor GitHub App (<c>AutoDev:Governor</c>, spec Sections 3.1, 8.4, 8.6 and 8.10).</summary>
public sealed class GovernorOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Governor";

    /// <summary>The required check the Governor posts; rulesets pin it to this app.</summary>
    public const string CheckName = "autodev/governance";

    /// <summary>The Governor app's webhook secret (Key Vault in production).</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>The Governor app's client ID: the <c>iss</c> of its app JWTs.</summary>
    public string? AppClientId { get; set; }

    /// <summary>The installation of the Governor app on the organization.</summary>
    public long InstallationId { get; set; }

    /// <summary>The versioned Key Vault RSA key that signs app JWTs (RS256, non-exportable).</summary>
    public Uri? AppKeyUri { get; set; }

    /// <summary>Local mode only: a PEM private key of a test app (user-secrets).</summary>
    public string? LocalAppPrivateKeyPem { get; set; }

    /// <summary>The repos governed by the Section 8.10 rules, <c>owner/name</c>: <c>autodev-config</c> and <c>autodev-policy</c>.</summary>
    public List<string> ConfigRepos { get; set; } = [];

    /// <summary>Other onboarded repos whose open PRs the reconciler re-evaluates every 10 minutes.</summary>
    public List<string> ReconcileRepos { get; set; } = [];

    /// <summary>CODEOWNER teams of the config repos, <c>org/team-slug</c> (spec Section 8.10: AI Platform and Security).</summary>
    public string AiPlatformTeam { get; set; } = "";
    public string SecurityTeam { get; set; } = "";

    /// <summary>The RAI Board delegates team, <c>org/team-slug</c>: sign-off for a new agent or a wider tool allowlist.</summary>
    public string RaiBoardTeam { get; set; } = "";

    /// <summary>Checks that must have succeeded on the head SHA: the offline eval gate (spec Section 8.10).</summary>
    public List<string> EvidenceChecks { get; set; } = [];

    /// <summary>Paths whose change is a model change and needs a Model Change Record. AutoDev convention: <c>agents/*/model.yaml</c>.</summary>
    public List<string> ModelChangePaths { get; set; } = [];

    /// <summary>Tool allowlist files. AutoDev convention: <c>agents/*/tools.yaml</c>.</summary>
    public List<string> ToolPolicyPaths { get; set; } = [];

    /// <summary>The manifest whose addition is a new agent. AutoDev convention: <c>agents/*/agent.yaml</c>.</summary>
    public string AgentManifestPattern { get; set; } = "agents/*/agent.yaml";

    /// <summary>Where Model Change Records are added. AutoDev convention: <c>change-records/mcr/</c>.</summary>
    public string ModelChangeRecordPrefix { get; set; } = "change-records/mcr/";

    /// <summary>The Writer app's bot login: commits it authored make a PR governed (spec Section 8.4).</summary>
    public string WriterLogin { get; set; } = "autodev-writer[bot]";

    /// <summary>How often open PRs are re-evaluated (spec Section 8.4: every 10 min).</summary>
    public TimeSpan ReconcileInterval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>The webhook secret as bytes.</summary>
    public byte[] WebhookSecretBytes() => Encoding.UTF8.GetBytes(WebhookSecret ?? "");
}
