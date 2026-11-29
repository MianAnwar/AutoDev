using System.Security.Claims;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;

namespace AutoDev.Portal.Security;

/// <summary>
/// Who may see a case's dossier, artifacts and Glass Box timeline, and which cases <c>/cases</c> lists (spec Sections 3.1
/// and 9.1, review finding SEC-6). A security-sensitive case is limited to SEC (<see cref="ActorRole.SecurityChampion"/>)
/// and the CODEOWNERS of its scope when they are known. It fails closed: a case whose status the portal cannot read is
/// treated as security-sensitive.
/// TODO(spec §3.1): the per-case ACL for other cases (requester, channel members at intake, CODEOWNERS, platform roles) is
/// not applied; every signed-in user still sees cases that are not security-sensitive.
/// </summary>
public static class CaseAccess
{
    /// <summary>True when <paramref name="user"/> may view the case of <paramref name="status"/>.</summary>
    /// <param name="status">The case status; null when the portal could not read it (treated as security-sensitive).</param>
    /// <param name="codeownerOids">The CODEOWNERS of the case's scope, or null when unknown.</param>
    public static bool MayView(ClaimsPrincipal user, CaseStatus? status, IReadOnlyCollection<string>? codeownerOids = null)
    {
        if (status is { SecuritySensitive: false }) return true;
        if (PortalClaims.HasRole(user, ActorRole.SecurityChampion)) return true;
        return codeownerOids is not null && PortalClaims.Oid(user) is { } oid && codeownerOids.Contains(oid, StringComparer.Ordinal);
    }

    /// <summary>The cases of <paramref name="cases"/> that <paramref name="user"/> may see listed.</summary>
    public static IReadOnlyList<CaseStatus> Visible(ClaimsPrincipal user, IEnumerable<CaseStatus> cases) =>
        cases.Where(status => MayView(user, status)).ToList();
}
