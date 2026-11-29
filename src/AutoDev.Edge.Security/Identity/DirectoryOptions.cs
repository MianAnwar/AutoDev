using AutoDev.Contracts.Model;

namespace AutoDev.Edge.Security.Identity;

/// <summary>Directory settings (<c>AutoDev:Directory</c>, spec Sections 8.1 and 8.5).</summary>
public sealed class DirectoryOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Directory";

    /// <summary>Microsoft Graph base URL.</summary>
    public Uri GraphBaseUrl { get; set; } = new("https://graph.microsoft.com/v1.0/");

    /// <summary>Slack Web API base URL.</summary>
    public Uri SlackApiBaseUrl { get; set; } = new("https://slack.com/api/");

    /// <summary>How long a Slack-to-Entra mapping is cached (spec Section 8.5: 15 min).</summary>
    public TimeSpan MappingCacheDuration { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Entra group object IDs per role name (an <see cref="ActorRole"/> name), for example <c>PlanApprover</c> = every
    /// <c>grp-autodev-approvers-&lt;team&gt;</c> group, <c>SecurityChampion</c> = the SEC group.
    /// </summary>
    public Dictionary<string, List<string>> RoleGroups { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Local mode only: Slack <c>{teamId}:{userId}</c> to Entra object ID. Configuration uses <c>{teamId}/{userId}</c>, because
    /// <c>:</c> separates configuration keys (for example <c>AutoDev__Directory__LocalSlackUsers__TLOCAL/ULOCAL</c>).
    /// </summary>
    public Dictionary<string, string> LocalSlackUsers { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Local mode only: Entra object ID to role names. Users absent here and from <see cref="LocalSlackUsers"/> are unknown.</summary>
    public Dictionary<string, List<string>> LocalRoles { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The configured role-to-group map, parsed; unknown role names fail start-up validation.</summary>
    public IReadOnlyList<(ActorRole Role, string GroupId)> GroupsByRole() =>
        RoleGroups.SelectMany(r => r.Value.Select(g => (Enum.Parse<ActorRole>(r.Key), g))).ToList();

    /// <summary>True when every role name parses.</summary>
    public bool RoleNamesValid() =>
        RoleGroups.Keys.Concat(LocalRoles.Values.SelectMany(v => v)).All(name => Enum.TryParse<ActorRole>(name, out _));
}
