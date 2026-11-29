using AutoDev.Contracts;
using AutoDev.Governor.GitHub;
using AutoDev.Governor.Rules;

namespace AutoDev.Governor.Service;

/// <summary>
/// Evaluates one PR and posts <c>autodev/governance</c> on its head SHA (spec Sections 8.4 and 8.10): the Section 8.10 rules for
/// the config and policy repos; fail closed for governed target-repo PRs until the G2 rules exist; "not applicable" success
/// for everything else. Team rosters are cached for the reconcile interval.
/// </summary>
public sealed class GovernorEvaluator(IGovernorGitHub github, GovernorOptions options, TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (IReadOnlySet<string> Members, DateTimeOffset Until)> _teams = new(StringComparer.Ordinal);

    /// <summary>Evaluates PR <paramref name="number"/> of <paramref name="repo"/> and posts the check.</summary>
    public async Task<GovernanceVerdict> EvaluateAsync(RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        PullRequestSnapshot pr = await github.GetPullRequestAsync(repo, number, cancellationToken).ConfigureAwait(false);
        GovernanceVerdict verdict;
        if (options.ConfigRepos.Contains(repo.FullName(), StringComparer.OrdinalIgnoreCase))
        {
            TeamRoster roster = await RosterAsync([options.AiPlatformTeam, options.SecurityTeam, options.RaiBoardTeam], cancellationToken).ConfigureAwait(false);
            verdict = ConfigChangeRules.Evaluate(pr, roster, options);
        }
        else
        {
            verdict = GovernedPrClassifier.IsGoverned(pr, options.WriterLogin) ? GovernedPrClassifier.FailClosed() : GovernanceVerdict.NotApplicable();
        }
        await github.PostCheckAsync(repo, pr.HeadSha, verdict, cancellationToken).ConfigureAwait(false);
        return verdict;
    }

    private async Task<TeamRoster> RosterAsync(IReadOnlyList<string> teams, CancellationToken cancellationToken)
    {
        var members = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        DateTimeOffset now = time.GetUtcNow();
        foreach (string team in teams.Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.Ordinal))
        {
            (IReadOnlySet<string> Members, DateTimeOffset Until) cached;
            lock (_gate) cached = _teams.GetValueOrDefault(team);
            if (cached.Members is null || now >= cached.Until)
            {
                cached = (await github.GetTeamMembersAsync(team, cancellationToken).ConfigureAwait(false), now + options.ReconcileInterval);
                lock (_gate) _teams[team] = cached;
            }
            members[team] = cached.Members;
        }
        return new TeamRoster(members);
    }
}
