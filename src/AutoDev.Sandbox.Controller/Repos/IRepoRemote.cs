using AutoDev.Contracts;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>Where repositories come from: GitHub through the proxy with a read-only token, or local paths in Local mode.</summary>
public interface IRepoRemote
{
    /// <summary>The access details for <paramref name="repo"/>.</summary>
    Task<RepoRemoteAccess> GetAsync(RepoId repo, CancellationToken cancellationToken);
}
