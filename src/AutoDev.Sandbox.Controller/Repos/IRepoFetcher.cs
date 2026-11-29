using AutoDev.Contracts;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>
/// <c>repo-fetcher</c> (spec Sections 2.3 row 12 and 3.1): the only sandbox-side component with GitHub egress and a read
/// token. It pins branches to SHAs and builds git bundles at the pinned SHA with bounded history; pods get only bundles.
/// </summary>
public interface IRepoFetcher
{
    /// <summary>The SHA the branch points at now.</summary>
    Task<string> ResolveBranchAsync(RepoId repo, string branch, CancellationToken cancellationToken);

    /// <summary>The bundle at <paramref name="sha"/>, from the cache or freshly built.</summary>
    Task<RepoBundle> GetBundleAsync(RepoId repo, string sha, CancellationToken cancellationToken);

    /// <summary>A local bare clone at <paramref name="sha"/> (repo maps and evidence checks run here, outside any pod).</summary>
    Task<string> GetBareRepoAsync(RepoId repo, string sha, CancellationToken cancellationToken);
}
