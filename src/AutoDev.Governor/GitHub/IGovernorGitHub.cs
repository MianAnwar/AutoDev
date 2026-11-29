using AutoDev.Contracts;
using AutoDev.Governor.Rules;

namespace AutoDev.Governor.GitHub;

/// <summary>
/// The GitHub calls of the Governor app (Checks write, Pull requests read, Contents read, Members read; spec Section 8.6).
/// </summary>
public interface IGovernorGitHub
{
    /// <summary>Head, files, reviews, commits and the head SHA's check runs of one PR.</summary>
    Task<PullRequestSnapshot> GetPullRequestAsync(RepoId repo, int number, CancellationToken cancellationToken = default);

    /// <summary>The member logins of <c>org/team-slug</c>.</summary>
    Task<IReadOnlySet<string>> GetTeamMembersAsync(string team, CancellationToken cancellationToken = default);

    /// <summary>Posts <c>autodev/governance</c> on <paramref name="headSha"/>.</summary>
    Task PostCheckAsync(RepoId repo, string headSha, GovernanceVerdict verdict, CancellationToken cancellationToken = default);

    /// <summary>The numbers of the open PRs of <paramref name="repo"/>.</summary>
    Task<IReadOnlyList<int>> ListOpenPullRequestsAsync(RepoId repo, CancellationToken cancellationToken = default);
}
