using AutoDev.Contracts.Model;

namespace AutoDev.Edge.Security.Identity;

/// <summary>The result of resolving a chat or portal user to an Entra object ID.</summary>
/// <param name="RejectReason">A stable code (for example <c>restricted</c>, <c>guest</c>, <c>not_found</c>); null when resolved.</param>
public sealed record DirectoryResult(string? EntraOid, string? RejectReason)
{
    /// <summary>True when the user resolved to an eligible Entra identity.</summary>
    public bool IsResolved => EntraOid is not null && RejectReason is null;

    /// <summary>A resolved identity.</summary>
    public static DirectoryResult Resolved(string entraOid) => new(entraOid, null);

    /// <summary>A rejected identity.</summary>
    public static DirectoryResult Rejected(string reason) => new(null, reason);
}

/// <summary>
/// Identity resolution (spec Section 8.5), used by the dispatcher for requesters and by the approval signer for clickers:
/// Slack user -> <c>users.info</c> -> email -> Microsoft Graph -> Entra object ID; Teams and portal users already carry
/// their object ID. Group roles always come from live membership.
/// </summary>
public interface IActorDirectory
{
    /// <summary>
    /// Resolves a Slack user, rejecting deleted, bot, <c>is_restricted</c>, <c>is_ultra_restricted</c> and <c>is_stranger</c>
    /// users and users of a foreign team. The mapping is cached for 15 minutes.
    /// </summary>
    Task<DirectoryResult> ResolveSlackUserAsync(string teamId, string userId, CancellationToken cancellationToken = default);

    /// <summary>Checks an Entra object ID (Teams <c>aadObjectId</c>, portal <c>oid</c>): disabled accounts and guests are ineligible.</summary>
    Task<DirectoryResult> ResolveEntraUserAsync(string entraOid, CancellationToken cancellationToken = default);

    /// <summary>Group roles from live membership (<c>checkMemberGroups</c>); never cached.</summary>
    Task<IReadOnlyList<ActorRole>> GetRolesAsync(string entraOid, CancellationToken cancellationToken = default);
}
