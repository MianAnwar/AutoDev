using AutoDev.Contracts.Model;

namespace AutoDev.Edge.Security.Identity;

/// <summary>
/// Local mode and test directory: Slack users and roles come from <see cref="DirectoryOptions.LocalSlackUsers"/> and
/// <see cref="DirectoryOptions.LocalRoles"/>. Unknown users are rejected, as in production.
/// </summary>
public sealed class InMemoryActorDirectory(DirectoryOptions options) : IActorDirectory
{
    /// <inheritdoc />
    public Task<DirectoryResult> ResolveSlackUserAsync(string teamId, string userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(options.LocalSlackUsers.TryGetValue($"{teamId}:{userId}", out string? oid)
                || options.LocalSlackUsers.TryGetValue($"{teamId}/{userId}", out oid)
            ? DirectoryResult.Resolved(oid)
            : DirectoryResult.Rejected("not_found"));

    /// <inheritdoc />
    public Task<DirectoryResult> ResolveEntraUserAsync(string entraOid, CancellationToken cancellationToken = default) =>
        Task.FromResult(IsKnown(entraOid) ? DirectoryResult.Resolved(entraOid) : DirectoryResult.Rejected("not_found"));

    /// <inheritdoc />
    public Task<IReadOnlyList<ActorRole>> GetRolesAsync(string entraOid, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ActorRole>>(options.LocalRoles.TryGetValue(entraOid, out List<string>? roles)
            ? roles.Select(Enum.Parse<ActorRole>).Distinct().ToList()
            : []);

    private bool IsKnown(string oid) =>
        options.LocalRoles.ContainsKey(oid) || options.LocalSlackUsers.Values.Contains(oid, StringComparer.Ordinal);
}
