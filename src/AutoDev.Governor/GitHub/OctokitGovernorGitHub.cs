using AutoDev.Contracts;
using AutoDev.Governor.Rules;
using Octokit;

namespace AutoDev.Governor.GitHub;

/// <summary>
/// <see cref="IGovernorGitHub"/> on Octokit 14 with the Governor's installation token.
/// VERIFY(spec §11.2): Octokit 14 member names used here (<c>PullRequest.Review.GetAll</c>, <c>Check.Run.GetAllForReference</c>,
/// <c>Organization.Team.GetByName</c>) and that the eval gate reports as a check run rather than a commit status.
/// </summary>
public sealed class OctokitGovernorGitHub(GitHubAppTokens tokens) : IGovernorGitHub
{
    /// <inheritdoc />
    public async Task<PullRequestSnapshot> GetPullRequestAsync(RepoId repo, int number, CancellationToken cancellationToken = default)
    {
        GitHubClient client = await tokens.CreateClientAsync(cancellationToken).ConfigureAwait(false);
        PullRequest pr = await client.PullRequest.Get(repo.Owner, repo.Name, number).ConfigureAwait(false);
        IReadOnlyList<PullRequestFile> files = await client.PullRequest.Files(repo.Owner, repo.Name, number).ConfigureAwait(false);
        IReadOnlyList<PullRequestReview> reviews = await client.PullRequest.Review.GetAll(repo.Owner, repo.Name, number).ConfigureAwait(false);
        IReadOnlyList<PullRequestCommit> commits = await client.PullRequest.Commits(repo.Owner, repo.Name, number).ConfigureAwait(false);
        CheckRunsResponse checks = await client.Check.Run.GetAllForReference(repo.Owner, repo.Name, pr.Head.Sha).ConfigureAwait(false);

        return new PullRequestSnapshot(repo.FullName(), number, pr.Head.Sha, pr.Head.Ref, pr.User.Login,
            files.Select(f => new ChangedFile(f.FileName, f.Status, f.PreviousFileName)).ToList(),
            reviews.Where(r => r.User is not null).Select(r => new ReviewFact(r.User.Login, r.State.StringValue, r.CommitId, r.SubmittedAt)).ToList(),
            commits.Select(c => new CommitFact(c.Sha, c.Author?.Login, GovernedPrClassifier.HasAutoDevTrailer(c.Commit?.Message))).ToList(),
            checks.CheckRuns.Select(c => new CheckFact(c.Name, c.Conclusion?.StringValue)).ToList());
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> GetTeamMembersAsync(string team, CancellationToken cancellationToken = default)
    {
        string[] parts = team.Split('/');
        if (parts.Length != 2) throw new ArgumentException("Expected org/team-slug", nameof(team));
        GitHubClient client = await tokens.CreateClientAsync(cancellationToken).ConfigureAwait(false);
        Team found = await client.Organization.Team.GetByName(parts[0], parts[1]).ConfigureAwait(false);
        IReadOnlyList<User> members = await client.Organization.Team.GetAllMembers(found.Id).ConfigureAwait(false);
        return members.Select(m => m.Login).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <inheritdoc />
    public async Task PostCheckAsync(RepoId repo, string headSha, GovernanceVerdict verdict, CancellationToken cancellationToken = default)
    {
        GitHubClient client = await tokens.CreateClientAsync(cancellationToken).ConfigureAwait(false);
        await client.Check.Run.Create(repo.Owner, repo.Name, new NewCheckRun(GovernorOptions.CheckName, headSha)
        {
            Status = CheckStatus.Completed,
            Conclusion = verdict.Conclusion == GovernanceConclusion.Success ? CheckConclusion.Success : CheckConclusion.Failure,
            Output = new NewCheckRunOutput(verdict.Title, verdict.Summary()),
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<int>> ListOpenPullRequestsAsync(RepoId repo, CancellationToken cancellationToken = default)
    {
        GitHubClient client = await tokens.CreateClientAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<PullRequest> open = await client.PullRequest.GetAllForRepository(repo.Owner, repo.Name,
            new PullRequestRequest { State = ItemStateFilter.Open }).ConfigureAwait(false);
        return open.Select(p => p.Number).ToList();
    }
}
