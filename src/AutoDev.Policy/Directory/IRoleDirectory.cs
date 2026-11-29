using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Directory;

/// <summary>
/// The role directory behind approver snapshots (spec Sections 8.1, 8.4 and 8.5): Entra groups, team roles and the
/// mapping from CODEOWNERS handles to Entra object IDs. Production uses Microsoft Graph and EMU identity mapping.
/// </summary>
public interface IRoleDirectory
{
    /// <summary>Entra object IDs in <paramref name="group"/> (for example <c>grp-autodev-approvers-timekeeping</c>).</summary>
    Task<IReadOnlySet<string>> GetGroupMembersAsync(string group, CancellationToken cancellationToken);

    /// <summary>Team roles by object ID: EngineeringManager, TechLead, ProductOwner, SecurityChampion, Director.</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<ActorRole>>> GetTeamRolesAsync(string team, CancellationToken cancellationToken);

    /// <summary>Object IDs behind CODEOWNERS handles (users and teams).</summary>
    Task<IReadOnlySet<string>> ResolveHandlesAsync(IReadOnlyList<string> handles, CancellationToken cancellationToken);
}
