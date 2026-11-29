using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Contracts;
using AutoDev.Policy.Directory;

namespace AutoDev.Activities.Integrations.Approvers;

/// <summary>
/// Production <see cref="ICodeOwnersSource"/> (spec Section 8.4): the repo's CODEOWNERS at the given SHA (the default branch
/// head when null), read through the read-only GitHub App. A repo without CODEOWNERS has no owners, so nobody qualifies
/// as a Plan Approver through it (fail closed).
/// </summary>
public sealed class GitHubCodeOwnersSource(IGitHubReader github) : ICodeOwnersSource
{
    /// <inheritdoc />
    public async Task<CodeOwnersFile> GetAsync(RepoId repo, string? baseSha, CancellationToken cancellationToken) =>
        await github.GetCodeOwnersAsync(repo, baseSha, cancellationToken) is { } text ? CodeOwnersFile.Parse(text) : CodeOwnersFile.Empty;
}
