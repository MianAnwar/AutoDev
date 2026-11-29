using System.Text;

namespace AutoDev.Governor.Rules;

/// <summary>The check conclusion the Governor posts.</summary>
public enum GovernanceConclusion
{
    Success,
    Failure,
}

/// <summary>One evaluated rule; <paramref name="Detail"/> states the reason (spec Section 8.4: every failure states its reason).</summary>
public sealed record RuleResult(string Id, bool Passed, string Detail);

/// <summary>The <c>autodev/governance</c> result for one head SHA.</summary>
public sealed record GovernanceVerdict(GovernanceConclusion Conclusion, string Title, IReadOnlyList<RuleResult> Rules)
{
    /// <summary>Not a governed PR: success with "not applicable" (spec Section 8.4).</summary>
    public static GovernanceVerdict NotApplicable() =>
        new(GovernanceConclusion.Success, "Not applicable: not an AutoDev-governed pull request", []);

    /// <summary>Success when every rule passed, otherwise failure.</summary>
    public static GovernanceVerdict From(string subject, IReadOnlyList<RuleResult> rules)
    {
        int failed = rules.Count(r => !r.Passed);
        return failed == 0
            ? new(GovernanceConclusion.Success, $"{subject}: all {rules.Count} rules pass", rules)
            : new(GovernanceConclusion.Failure, $"{subject}: {failed} of {rules.Count} rules fail", rules);
    }

    /// <summary>The check output summary: one line per rule, failures first.</summary>
    public string Summary()
    {
        if (Rules.Count == 0) return Title;
        var text = new StringBuilder();
        foreach (RuleResult rule in Rules.OrderBy(r => r.Passed))
            text.Append("- ").Append(rule.Passed ? "pass" : "FAIL").Append(" `").Append(rule.Id).Append("`: ").Append(rule.Detail).Append('\n');
        return text.ToString();
    }
}
