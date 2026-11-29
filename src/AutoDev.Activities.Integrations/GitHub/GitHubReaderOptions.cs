using AutoDev.GitHubApps;

namespace AutoDev.Activities.Integrations.GitHub;

/// <summary>Options bound from <c>AutoDev:GitHubReader</c>: the read-only App of the integrations pool (spec Section 8.6).</summary>
public sealed class GitHubReaderOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:GitHubReader";

    /// <summary><c>Fake</c> or <c>GitHub</c>. Defaults by mode: Local is Fake, Production is GitHub.</summary>
    public string? Api { get; set; }

    /// <summary>The read-only App (Contents, Pull requests and Members read; no write permission).</summary>
    public GitHubAppOptions App { get; set; } = new();
}
