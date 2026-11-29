using Microsoft.Extensions.Options;

namespace AutoDev.GitHubApps.Directory;

/// <summary>
/// A principal directory over configuration. It holds identifiers only (no names or emails beyond the UPN).
/// </summary>
// TODO(spec §8.5): resolve through Microsoft Graph (UPN, aadObjectId) and SCIM (Slack user ID) with a 15-minute cache;
// Microsoft.Graph is not pinned in Directory.Packages.props yet, so the map is configured per environment.
public sealed class ConfiguredPrincipalDirectory(IOptionsMonitor<DirectoryOptions> options) : IPrincipalDirectory
{
    /// <inheritdoc />
    public Task<PrincipalRecord?> FindAsync(string entraOid, CancellationToken cancellationToken = default) =>
        Task.FromResult(options.CurrentValue.Principals.TryGetValue(entraOid, out PrincipalRecord? record) ? record with { EntraOid = entraOid } : null);

    /// <inheritdoc />
    public Task<PrincipalRecord?> FindByGitHubLoginAsync(string login, CancellationToken cancellationToken = default) =>
        Task.FromResult(options.CurrentValue.Principals
            .Where(p => string.Equals(p.Value.GitHubLogin, login, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Value with { EntraOid = p.Key })
            .FirstOrDefault());
}
