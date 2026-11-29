namespace AutoDev.Contracts.Model;

/// <summary>Helpers for <see cref="ActorRole"/> (spec Section 8.1).</summary>
public static class ActorRoleExtensions
{
    /// <summary>
    /// True for the contextual roles (Requester, CaseOwner): they are decided by comparing object IDs with the case, not
    /// by live group membership, so a token's live roles never confirm or deny them.
    /// </summary>
    public static bool IsContextual(this ActorRole role) => role is ActorRole.Requester or ActorRole.CaseOwner;
}
