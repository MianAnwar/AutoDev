using System.Text;

namespace AutoDev.Ingress;

/// <summary>Settings of <c>autodev-ingress</c> (<c>AutoDev:Ingress</c>, spec Sections 3.1, 3.2 and 10.1).</summary>
public sealed class IngressOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Ingress";

    /// <summary>
    /// The tenant this deployment serves (storage account and inbox rows).
    /// TODO(spec §9.1): one ingress per tenant is assumed; routing a shared Slack workspace to tenants by channel is not built.
    /// </summary>
    public string Tenant { get; set; } = "";

    /// <summary>The GitHub App webhook secret (Key Vault in production).</summary>
    public string? GitHubWebhookSecret { get; set; }

    /// <summary>Only PRs whose head ref starts with this prefix are AutoDev's (spec Section 8.6: <c>autodev/{caseId}/v{n}</c>).</summary>
    public string GitHubBranchPrefix { get; set; } = "autodev/";

    /// <summary>Request body caps per source; larger requests get 413 before any parsing.</summary>
    public int SlackMaxBytes { get; set; } = 512 * 1024;
    public int TeamsMaxBytes { get; set; } = 512 * 1024;
    public int GitHubMaxBytes { get; set; } = 5 * 1024 * 1024;
    public int DevMaxBytes { get; set; } = 64 * 1024;

    /// <summary>Sustained requests per second per source (token bucket; bursts up to twice this).</summary>
    public int SlackPermitsPerSecond { get; set; } = 50;
    public int TeamsPermitsPerSecond { get; set; } = 50;
    public int GitHubPermitsPerSecond { get; set; } = 50;
    public int DevPermitsPerSecond { get; set; } = 5;

    /// <summary>The GitHub webhook secret as bytes.</summary>
    public byte[] GitHubSecretBytes() => Encoding.UTF8.GetBytes(GitHubWebhookSecret ?? "");
}
