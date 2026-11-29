namespace AutoDev.Policy.Rules;

/// <summary><c>routing.yaml</c>: the service catalog excerpt that decides eligibility and owners (spec Sections 2.3 row 9, 9.1 and 9.2).</summary>
public sealed class RoutingPolicy
{
    /// <summary>LOBs that are never in scope (LEGACY divested to divested acquirer org).</summary>
    public List<string> DivestedLobs { get; set; } = [];

    /// <summary>ALPHA, BETA, GAMMA, DELTA, EPSILON, ZETA.</summary>
    public List<string> AllowedLobs { get; set; } = [];

    /// <summary>Case kinds AutoDev works on; others close early.</summary>
    public List<string> SupportedKinds { get; set; } = [];

    /// <summary>Keyword heuristics that set <c>securitySensitive</c>; no model output can clear it.</summary>
    public List<string> SecurityKeywords { get; set; } = [];

    public ChannelRule? AppSecChannel { get; set; }

    public ChannelRule? ShadowChannel { get; set; }

    /// <summary>
    /// The bot organization that owns the per-repo forks AutoDev pushes to (<c>ssi-autodev/{repo}</c>, spec
    /// Section 8.6). A repo may override it with <see cref="RepoRule.ForkOwner"/>.
    /// </summary>
    public string? ForkOwner { get; set; }

    public List<RepoRule> Repos { get; set; } = [];
}
