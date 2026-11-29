namespace AutoDev.Governor.Rules;

/// <summary>
/// Which target-repo PRs are governed (spec Section 8.4): any commit with an <c>AutoDev-Case</c> trailer or authored by the
/// Writer, or a head ref under <c>autodev/</c>.
/// </summary>
public static class GovernedPrClassifier
{
    /// <summary>True when <paramref name="pr"/> is governed.</summary>
    public static bool IsGoverned(PullRequestSnapshot pr, string writerLogin) =>
        pr.HeadRef.StartsWith("autodev/", StringComparison.Ordinal)
        || pr.Commits.Any(c => c.HasAutoDevTrailer || string.Equals(c.AuthorLogin, writerLogin, StringComparison.OrdinalIgnoreCase));

    /// <summary>True when a commit message carries the <c>AutoDev-Case:</c> trailer on a line of its own.</summary>
    public static bool HasAutoDevTrailer(string? message) =>
        message is not null && message.Split('\n').Any(line => line.TrimEnd('\r').StartsWith("AutoDev-Case:", StringComparison.Ordinal));

    /// <summary>
    /// The verdict for a governed target-repo PR. The G2 rules (signed <c>gate.decision</c> against the plan digest and scope,
    /// tier from the actual diff, a passing <c>verify.report</c> for the latest AutoDev commit, review counts and separation of
    /// duties, reviewed human pushes, no K2/K3 switch for the repo, a verified ledger chain, one open PR per case) are not
    /// built yet, so the check fails closed rather than passing an unverified PR.
    /// TODO(spec §8.4): evaluate rules 1 to 7 from the artifact store, ledger and kill-switch store.
    /// </summary>
    public static GovernanceVerdict FailClosed() =>
        GovernanceVerdict.From("AutoDev governance (spec 8.4)",
            [new RuleResult("g2_rules", false, "G2 evaluation of governed pull requests is not implemented yet; the check fails closed")]);
}
