using AutoDev.GitHubApps;

namespace AutoDev.Activities.GitHubWriter;

/// <summary>Options bound from <c>AutoDev:GitHubWriter</c> (spec Sections 3.1 and 8.6).</summary>
public sealed class GitHubWriterOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:GitHubWriter";

    /// <summary>The bot organization that owns the per-repo forks, for example <c>ssi-autodev</c>.</summary>
    public string BotOrg { get; set; } = "";

    /// <summary>The tenant this worker serves (one Temporal namespace per tenant); used for ledger events of PR-only requests.</summary>
    public string Tenant { get; set; } = "";

    /// <summary><c>Fake</c> (in-memory GitHub) or <c>GitHub</c>. Defaults by mode: Local is Fake, Production is GitHub.</summary>
    public string? Api { get; set; }

    /// <summary>The Writer App.</summary>
    public GitHubAppOptions App { get; set; } = new();
}
