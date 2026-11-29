namespace AutoDev.Governor.Rules;

/// <summary>Team membership read for one evaluation: team (<c>org/slug</c>) to member logins.</summary>
public sealed record TeamRoster(IReadOnlyDictionary<string, IReadOnlySet<string>> Members)
{
    /// <summary>True when <paramref name="login"/> is in <paramref name="team"/>.</summary>
    public bool IsMember(string team, string login) =>
        Members.TryGetValue(team, out IReadOnlySet<string>? logins) && logins.Contains(login);
}

/// <summary>
/// The Section 8.10 rules for PRs to <c>autodev-config</c> and <c>autodev-policy</c> (SOC 2 CC8.1 for AutoDev's own changes):
/// <list type="number">
/// <item><c>approval.ai_platform</c> and <c>approval.security</c>: the CODEOWNER teams each approve, through two different
/// people, neither the author, on the current head SHA (stale approvals do not count);</item>
/// <item><c>no_changes_requested</c>: no member of either team has an outstanding change request;</item>
/// <item><c>eval_gate</c>: every evidence check (the offline eval gate) succeeded on the head SHA;</item>
/// <item><c>model_change_record</c>: a model change adds a Model Change Record in the same PR;</item>
/// <item><c>rai_board</c>: a new agent or a tool allowlist change is approved by a RAI Board delegate.</item>
/// </list>
/// Pure: the same snapshot and roster always give the same verdict.
/// TODO(spec §8.10): the spec names the controls, not their evidence; the paths, the MCR folder and the check names are
/// AutoDev conventions in <see cref="GovernorOptions"/>. Tool allowlist changes are treated as widening until a diff-aware
/// comparison exists.
/// </summary>
public static class ConfigChangeRules
{
    /// <summary>Evaluates <paramref name="pr"/>.</summary>
    public static GovernanceVerdict Evaluate(PullRequestSnapshot pr, TeamRoster roster, GovernorOptions options)
    {
        IReadOnlyList<ReviewFact> latest = LatestReviews(pr);
        List<string> approvers = latest
            .Where(r => r.State == "APPROVED" && r.CommitId == pr.HeadSha && !string.Equals(r.Login, pr.AuthorLogin, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Login)
            .ToList();
        List<string> platform = approvers.Where(l => roster.IsMember(options.AiPlatformTeam, l)).ToList();
        List<string> security = approvers.Where(l => roster.IsMember(options.SecurityTeam, l)).ToList();
        bool distinctPair = platform.Any(p => security.Any(s => !string.Equals(p, s, StringComparison.OrdinalIgnoreCase)));

        var rules = new List<RuleResult>
        {
            new("approval.ai_platform", platform.Count > 0,
                platform.Count > 0 ? $"approved by {string.Join(", ", platform)}" : $"needs an approval from {options.AiPlatformTeam} on {Short(pr.HeadSha)}"),
            new("approval.security", security.Count > 0 && distinctPair,
                security.Count == 0 ? $"needs an approval from {options.SecurityTeam} on {Short(pr.HeadSha)}"
                : distinctPair ? $"approved by {string.Join(", ", security)}"
                : "the AI Platform and Security approvals must come from two different people"),
        };

        List<string> blocking = latest
            .Where(r => r.State == "CHANGES_REQUESTED" && (roster.IsMember(options.AiPlatformTeam, r.Login) || roster.IsMember(options.SecurityTeam, r.Login)))
            .Select(r => r.Login)
            .ToList();
        rules.Add(new("no_changes_requested", blocking.Count == 0,
            blocking.Count == 0 ? "no outstanding change requests" : $"changes requested by {string.Join(", ", blocking)}"));

        List<string> missing = options.EvidenceChecks
            .Where(name => !pr.Checks.Any(c => c.Name == name && c.Conclusion == "success"))
            .ToList();
        rules.Add(new("eval_gate", options.EvidenceChecks.Count > 0 && missing.Count == 0,
            options.EvidenceChecks.Count == 0 ? "no evidence check is configured (fail closed)"
            : missing.Count == 0 ? $"{string.Join(", ", options.EvidenceChecks)} passed on {Short(pr.HeadSha)}"
            : $"missing a successful {string.Join(", ", missing)} on {Short(pr.HeadSha)}"));

        bool modelChange = pr.Files.Any(f => PathGlob.IsMatchAny(options.ModelChangePaths, f.Path));
        bool hasRecord = pr.Files.Any(f => f.Status == "added" && f.Path.StartsWith(options.ModelChangeRecordPrefix, StringComparison.Ordinal));
        rules.Add(new("model_change_record", !modelChange || hasRecord,
            !modelChange ? "no model change" : hasRecord ? "Model Change Record added" : $"a model change needs a record under {options.ModelChangeRecordPrefix}"));

        bool newAgent = pr.Files.Any(f => f.Status == "added" && PathGlob.IsMatch(options.AgentManifestPattern, f.Path));
        bool toolChange = pr.Files.Any(f => PathGlob.IsMatchAny(options.ToolPolicyPaths, f.Path) || (f.PreviousPath is { } previous
            && PathGlob.IsMatchAny(options.ToolPolicyPaths, previous)));
        List<string> board = approvers.Where(l => roster.IsMember(options.RaiBoardTeam, l)).ToList();
        bool needsBoard = newAgent || toolChange;
        rules.Add(new("rai_board", !needsBoard || board.Count > 0,
            !needsBoard ? "no new agent or tool allowlist change"
            : board.Count > 0 ? $"signed off by {string.Join(", ", board)}"
            : $"a new agent or a tool allowlist change needs an approval from {options.RaiBoardTeam}"));

        return GovernanceVerdict.From("AutoDev change governance (spec 8.10)", rules);
    }

    /// <summary>Each reviewer's latest decisive review (comments do not change a reviewer's state).</summary>
    public static IReadOnlyList<ReviewFact> LatestReviews(PullRequestSnapshot pr) =>
        pr.Reviews
            .Where(r => r.State is "APPROVED" or "CHANGES_REQUESTED" or "DISMISSED")
            .GroupBy(r => r.Login, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(r => r.SubmittedAt).Last())
            .ToList();

    private static string Short(string sha) => sha.Length > 7 ? sha[..7] : sha;
}
