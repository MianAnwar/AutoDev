namespace AutoDev.GitHubApps.Directory;

/// <summary>Resolves Entra object IDs to the identities each system needs (spec Sections 8.5 and 8.6).</summary>
public interface IPrincipalDirectory
{
    /// <summary>The record for <paramref name="entraOid"/>, or null when the person is unknown.</summary>
    Task<PrincipalRecord?> FindAsync(string entraOid, CancellationToken cancellationToken = default);

    /// <summary>The record whose GitHub login is <paramref name="login"/> (case-insensitive), or null.</summary>
    Task<PrincipalRecord?> FindByGitHubLoginAsync(string login, CancellationToken cancellationToken = default);
}
