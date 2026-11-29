using AutoDev.Contracts;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>Local mode: repositories from <c>AutoDev:Sandbox:LocalRepos</c> (owner/name to a local path), file transport only.</summary>
public sealed class LocalRepoRemote(IOptions<SandboxOptions> options) : IRepoRemote
{
    private static readonly IReadOnlyDictionary<string, string> FileOnly = new Dictionary<string, string> { ["GIT_ALLOW_PROTOCOL"] = "file" };

    /// <inheritdoc />
    public Task<RepoRemoteAccess> GetAsync(RepoId repo, CancellationToken cancellationToken)
    {
        if (!options.Value.LocalRepos.TryGetValue(repo.FullName(), out string? path) || !Directory.Exists(path))
            throw new ApplicationFailureException("Repository not configured", errorType: ErrorTypes.GitHubNotFound, nonRetryable: true);
        return Task.FromResult(new RepoRemoteAccess(Path.GetFullPath(path), FileOnly));
    }
}
