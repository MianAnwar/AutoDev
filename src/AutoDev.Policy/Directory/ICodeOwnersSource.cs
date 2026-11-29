using AutoDev.Contracts;

namespace AutoDev.Policy.Directory;

/// <summary>Reads a repo's CODEOWNERS at a commit (spec Section 8.4). Production reads it through the GitHub reader.</summary>
public interface ICodeOwnersSource
{
    /// <summary>The CODEOWNERS file of <paramref name="repo"/> at <paramref name="baseSha"/> (the default branch head when null).</summary>
    Task<CodeOwnersFile> GetAsync(RepoId repo, string? baseSha, CancellationToken cancellationToken);
}
