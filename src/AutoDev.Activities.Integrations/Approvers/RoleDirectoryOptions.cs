using AutoDev.Contracts.Model;

namespace AutoDev.Activities.Integrations.Approvers;

/// <summary>
/// Settings of <see cref="GraphRoleDirectory"/>, bound from <c>AutoDev:Directory</c> (spec Sections 8.1, 8.4 and 8.5).
/// <see cref="GraphBaseUrl"/> is the same key the edge services' Graph directory reads.
/// </summary>
public sealed class RoleDirectoryOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Directory";

    /// <summary>The placeholder for the team name in <see cref="TeamRoleGroups"/>.</summary>
    public const string TeamPlaceholder = "{team}";

    /// <summary>Microsoft Graph base URL.</summary>
    public Uri GraphBaseUrl { get; set; } = new("https://graph.microsoft.com/v1.0/");

    /// <summary>
    /// The Entra group, by display name, that holds each team role (an <see cref="ActorRole"/> name), with
    /// <c>{team}</c> for the team, for example <c>EngineeringManager</c> = <c>grp-autodev-em-{team}</c>.
    /// VERIFY(spec §8.1): the spec names only <c>grp-autodev-approvers-&lt;team&gt;</c>; confirm the role group names with
    /// the identity team before Production.
    /// </summary>
    public Dictionary<string, string> TeamRoleGroups { get; set; } = new(StringComparer.Ordinal);

    /// <summary>A group with more members than this fails closed instead of being truncated.</summary>
    public int MaxGroupMembers { get; set; } = 5_000;

    /// <summary>The configured team roles, parsed.</summary>
    public IReadOnlyList<(ActorRole Role, string GroupTemplate)> TeamRoles() =>
        TeamRoleGroups.Select(r => (Enum.Parse<ActorRole>(r.Key), r.Value)).ToList();

    /// <summary>True when every role name parses and every template names the team.</summary>
    public bool IsValid() =>
        GraphBaseUrl.Scheme == Uri.UriSchemeHttps && MaxGroupMembers > 0 &&
        TeamRoleGroups.All(r => Enum.TryParse(r.Key, out ActorRole role) && Enum.IsDefined(role) && r.Value.Contains(TeamPlaceholder, StringComparison.Ordinal));
}
