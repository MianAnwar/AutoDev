namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>
/// <see cref="IRepoSnapshot"/> over the bare clone of a bundle (<c>git cat-file</c> on <c>{sha}:{path}</c>), so evidence is
/// checked at the pinned SHA outside any pod and nothing from the working tree can interfere.
/// </summary>
public sealed class GitRepoSnapshot(GitProcess git, string bareRepo, string sha) : IRepoSnapshot
{
    /// <inheritdoc />
    public async Task<string[]?> ReadLinesAsync(string path, CancellationToken cancellationToken)
    {
        GitResult type = await git.RunAsync(bareRepo, ["cat-file", "-t", $"{sha}:{path}"], null, cancellationToken);
        if (type.ExitCode != 0 || type.Stdout.Trim() != "blob") return null;
        string text = await git.RunCheckedAsync(bareRepo, ["cat-file", "blob", $"{sha}:{path}"], cancellationToken);
        return EvidenceValidator.Lines(text);
    }

    /// <inheritdoc />
    public async Task<bool> ExistsAsync(string path, CancellationToken cancellationToken) =>
        (await git.RunAsync(bareRepo, ["cat-file", "-e", $"{sha}:{path}"], null, cancellationToken)).ExitCode == 0;
}
