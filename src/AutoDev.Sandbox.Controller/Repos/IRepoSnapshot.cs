namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>Read access to the repository at one SHA, for <see cref="EvidenceValidator"/>.</summary>
public interface IRepoSnapshot
{
    /// <summary>The lines of a file at the SHA, or null when it is not a file there.</summary>
    Task<string[]?> ReadLinesAsync(string path, CancellationToken cancellationToken);

    /// <summary>True when the path is a file or directory at the SHA.</summary>
    Task<bool> ExistsAsync(string path, CancellationToken cancellationToken);
}
