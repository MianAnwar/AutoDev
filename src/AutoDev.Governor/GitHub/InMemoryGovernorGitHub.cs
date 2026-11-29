using AutoDev.Contracts;
using AutoDev.Governor.Rules;

namespace AutoDev.Governor.GitHub;

/// <summary>Local mode and tests: PR snapshots and team rosters set up in memory; posted checks are recorded.</summary>
public sealed class InMemoryGovernorGitHub : IGovernorGitHub
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Repo, int Number), PullRequestSnapshot> _prs = [];
    private readonly Dictionary<string, IReadOnlySet<string>> _teams = new(StringComparer.Ordinal);
    private readonly List<(string Repo, string HeadSha, GovernanceVerdict Verdict)> _checks = [];

    /// <summary>Adds or replaces a PR.</summary>
    public void SetPullRequest(PullRequestSnapshot pr)
    {
        lock (_gate) _prs[(pr.Repo, pr.Number)] = pr;
    }

    /// <summary>Sets the members of <c>org/team-slug</c>.</summary>
    public void SetTeam(string team, params string[] logins)
    {
        lock (_gate) _teams[team] = logins.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The checks posted so far.</summary>
    public IReadOnlyList<(string Repo, string HeadSha, GovernanceVerdict Verdict)> Checks
    {
        get
        {
            lock (_gate) return _checks.ToList();
        }
    }

    /// <inheritdoc />
    public Task<PullRequestSnapshot> GetPullRequestAsync(RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return _prs.TryGetValue((repo.FullName(), number), out PullRequestSnapshot? pr)
                ? Task.FromResult(pr)
                : throw new KeyNotFoundException($"No PR {repo.FullName()}#{number}");
        }
    }

    /// <inheritdoc />
    public Task<IReadOnlySet<string>> GetTeamMembersAsync(string team, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(_teams.GetValueOrDefault(team) ?? new HashSet<string>());
    }

    /// <inheritdoc />
    public Task PostCheckAsync(RepoId repo, string headSha, GovernanceVerdict verdict, CancellationToken cancellationToken = default)
    {
        lock (_gate) _checks.Add((repo.FullName(), headSha, verdict));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<int>> ListOpenPullRequestsAsync(RepoId repo, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<int>>(_prs.Keys.Where(k => k.Repo == repo.FullName()).Select(k => k.Number).ToList());
    }
}
