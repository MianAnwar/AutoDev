using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary>A repo's <c>risk-map.yaml</c> (spec Section 8.4): path globs to tiers and tags.</summary>
public sealed class RiskMap
{
    /// <summary><c>owner/name</c>.</summary>
    public string Repo { get; set; } = "";

    /// <summary>The tier of a path no rule matches.</summary>
    public RiskTier DefaultTier { get; set; } = RiskTier.Medium;

    /// <summary>Paths that CI executes (parsed from workflow <c>run:</c> steps at onboarding): protected.</summary>
    public List<string> CiExecutedPaths { get; set; } = [];

    public List<RiskRule> Rules { get; set; } = [];
}
