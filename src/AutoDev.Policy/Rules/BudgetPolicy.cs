using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary><c>budgets.yaml</c>: case caps, diff caps and changeset limits (spec Sections 5.3, 5.5 and 10.10).</summary>
public sealed class BudgetPolicy
{
    /// <summary>Low $25, Medium $40, High $60.</summary>
    public Dictionary<RiskTier, decimal> CaseCapsUsd { get; set; } = [];

    /// <summary>Low 50, Medium 400; High is the plan estimate plus <see cref="HighDiffCapPercentOverEstimate"/>.</summary>
    public Dictionary<RiskTier, int> DiffLineCaps { get; set; } = [];

    public int HighDiffCapPercentOverEstimate { get; set; } = 25;

    public int MaxImplementationAttempts { get; set; } = 3;

    /// <summary>Per-run agent caps; policy may only tighten the catalog values.</summary>
    public Dictionary<string, AgentBudgetRule> Agents { get; set; } = new(StringComparer.Ordinal);

    public ChangesetLimits Changeset { get; set; } = new();
}
