namespace AutoDev.Activities.FinOps;

/// <summary>Options bound from <c>AutoDev:FinOps</c> (spec Section 10.10). The Admin key itself lives only in Key Vault.</summary>
public sealed class FinOpsOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:FinOps";

    /// <summary><c>Fake</c> or <c>Anthropic</c>. Defaults by mode: Local is Fake, Production is Anthropic.</summary>
    public string? Api { get; set; }

    /// <summary>The Claude API base URL.</summary>
    public Uri AdminApiBaseUrl { get; set; } = new("https://api.anthropic.com/");

    /// <summary>The <c>anthropic-version</c> header of Admin API calls.</summary>
    public string AnthropicVersion { get; set; } = "2023-06-01";

    /// <summary>The Admin key secret per tenant, in the separate PIM-gated vault only <c>autodev-finops</c> can read.</summary>
    public Dictionary<string, Uri> AdminKeySecrets { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Local only: an Admin key from user-secrets (never set in Production).</summary>
    public string? AdminKey { get; set; }

    /// <summary>Drift above this percentage alerts (Section 10.10: 5%).</summary>
    public decimal DriftAlertPercent { get; set; } = 5m;

    /// <summary>Holds this old at reconciliation are committed in full (a lost worker never committed them).</summary>
    public TimeSpan StaleHoldAge { get; set; } = TimeSpan.FromHours(1);
}
