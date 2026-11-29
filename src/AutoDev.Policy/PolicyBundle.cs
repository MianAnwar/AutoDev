using AutoDev.Policy.Rules;

namespace AutoDev.Policy;

/// <summary>
/// One loaded, immutable <c>autodev-policy</c> release (spec Sections 8.3, 8.4 and 8.10). <see cref="Version"/> is the
/// release version plus a content hash, stamped on every decision so a decision can be replayed against its rules.
/// </summary>
public sealed record PolicyBundle(
    string Version,
    RoutingPolicy Routing,
    AutonomyPolicy Autonomy,
    ApprovalPolicy Approvals,
    ToolPolicy Tools,
    BudgetPolicy Budgets,
    IReadOnlyDictionary<string, RiskMap> RiskMaps)
{
    /// <summary>The catalog entry of <paramref name="repo"/> (<c>owner/name</c>), or null.</summary>
    public RepoRule? FindRepo(string? repo) =>
        repo is null ? null : Routing.Repos.FirstOrDefault(r => string.Equals(r.Repo, repo, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when <paramref name="component"/> is a catalog component: of <paramref name="repo"/> when that repo is in the
    /// catalog, else of any catalog repo (finding HYG-5; components come from model output and are checked like repos).
    /// </summary>
    public bool IsCatalogComponent(string? repo, string component) =>
        (FindRepo(repo) is { } rule ? rule.Components : Routing.Repos.SelectMany(r => r.Components))
            .Contains(component, StringComparer.OrdinalIgnoreCase);

    /// <summary>The risk map of <paramref name="repo"/>, or null (deny by default: no map means Restricted).</summary>
    public RiskMap? FindRiskMap(string repo) => RiskMaps.TryGetValue(repo, out RiskMap? map) ? map : null;

    /// <summary>The bot organization that owns <paramref name="repo"/>'s fork (spec Section 8.6), or null when none is named.</summary>
    public string? ForkOwnerOf(RepoRule repo) => repo.ForkOwner ?? Routing.ForkOwner;
}
