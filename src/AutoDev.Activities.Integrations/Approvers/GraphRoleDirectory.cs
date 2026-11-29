using System.Net.Http.Headers;
using System.Text.Json;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Contracts.Model;
using AutoDev.GitHubApps.Directory;
using AutoDev.Policy.Directory;
using Azure.Core;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Integrations.Approvers;

/// <summary>
/// Production <see cref="IRoleDirectory"/> (spec Sections 8.1, 8.4 and 8.5) over Microsoft Graph REST with the workload
/// identity, the same plain-HTTP approach as the edge services' <c>GraphActorDirectory</c> (Microsoft.Graph is not pinned):
/// group members are the enabled, non-guest users among the group's transitive members; team roles are members of the
/// configured role groups; CODEOWNERS handles resolve through GitHub team membership and the principal directory (the
/// EMU or SAML login to Entra mapping). Unknown groups and handles resolve to nobody, so eligibility fails closed.
/// VERIFY(spec §11.2): the Graph request shapes (<c>$filter</c> on <c>displayName</c>, <c>transitiveMembers/microsoft.graph.user</c>
/// with <c>$top=999</c> and <c>@odata.nextLink</c> paging) against the tenant.
/// </summary>
public sealed class GraphRoleDirectory(HttpClient http, TokenCredential credential, IGitHubReader github, IPrincipalDirectory principals,
    IOptions<RoleDirectoryOptions> options) : IRoleDirectory
{
    private const string GraphScope = "https://graph.microsoft.com/.default";

    /// <inheritdoc />
    public async Task<IReadOnlySet<string>> GetGroupMembersAsync(string group, CancellationToken cancellationToken)
    {
        string? id = await FindGroupIdAsync(group, cancellationToken);
        if (id is null) return new HashSet<string>(StringComparer.Ordinal);

        var members = new HashSet<string>(StringComparer.Ordinal);
        Uri? next = Relative($"groups/{id}/transitiveMembers/microsoft.graph.user?$select=id,accountEnabled,userType&$top=999");
        while (next is not null)
        {
            using JsonDocument page = await GetAsync(next, cancellationToken);
            foreach (JsonElement user in page.RootElement.GetProperty("value").EnumerateArray())
            {
                if (Eligible(user) && Text(user, "id") is { } oid) members.Add(oid);
            }
            if (members.Count > options.Value.MaxGroupMembers) throw new InvalidOperationException($"Group {group} has more members than the configured maximum");
            next = Text(page.RootElement, "@odata.nextLink") is { } link ? SameHost(link) : null;
        }
        return members;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<ActorRole>>> GetTeamRolesAsync(string team, CancellationToken cancellationToken)
    {
        var roles = new Dictionary<string, List<ActorRole>>(StringComparer.Ordinal);
        foreach ((ActorRole role, string template) in options.Value.TeamRoles())
        {
            string group = template.Replace(RoleDirectoryOptions.TeamPlaceholder, team, StringComparison.Ordinal);
            foreach (string oid in await GetGroupMembersAsync(group, cancellationToken))
            {
                if (!roles.TryGetValue(oid, out List<ActorRole>? held)) roles[oid] = held = [];
                if (!held.Contains(role)) held.Add(role);
            }
        }
        return roles.ToDictionary(r => r.Key, r => (IReadOnlyList<ActorRole>)r.Value, StringComparer.Ordinal);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <c>@login</c> is a user; <c>@org/team</c> expands to its active members (child teams included). Email handles are not
    /// resolved: TODO(spec §8.5) map them through Graph <c>mail</c> once a repo uses them.
    /// </remarks>
    public async Task<IReadOnlySet<string>> ResolveHandlesAsync(IReadOnlyList<string> handles, CancellationToken cancellationToken)
    {
        var logins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string handle in handles.Where(h => h.StartsWith('@')).Select(h => h[1..]))
        {
            string[] parts = handle.Split('/');
            if (parts.Length == 2) logins.UnionWith(await github.ListTeamMembersAsync(parts[0], parts[1], cancellationToken));
            else if (parts.Length == 1 && handle.Length > 0) logins.Add(handle);
        }
        var oids = new HashSet<string>(StringComparer.Ordinal);
        foreach (string login in logins)
        {
            if (await principals.FindByGitHubLoginAsync(login, cancellationToken) is { } person) oids.Add(person.EntraOid);
        }
        return oids;
    }

    // Display names are not unique in Entra: anything but exactly one match resolves to nobody.
    private async Task<string?> FindGroupIdAsync(string group, CancellationToken ct)
    {
        string filter = Uri.EscapeDataString($"displayName eq '{group.Replace("'", "''", StringComparison.Ordinal)}'");
        using JsonDocument result = await GetAsync(Relative($"groups?$filter={filter}&$select=id"), ct);
        JsonElement[] groups = result.RootElement.GetProperty("value").EnumerateArray().ToArray();
        return groups.Length == 1 ? Text(groups[0], "id") : null;
    }

    private async Task<JsonDocument> GetAsync(Uri uri, CancellationToken ct)
    {
        AccessToken token = await credential.GetTokenAsync(new TokenRequestContext([GraphScope]), ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        using HttpResponseMessage response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        await using Stream stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private Uri Relative(string path) => new(options.Value.GraphBaseUrl, path);

    // The workload token is only ever sent to the configured Graph host.
    private Uri SameHost(string link)
    {
        var uri = new Uri(link, UriKind.Absolute);
        return uri.Scheme == Uri.UriSchemeHttps && uri.Host == options.Value.GraphBaseUrl.Host ? uri : throw new InvalidOperationException("Unexpected Graph paging link");
    }

    private static bool Eligible(JsonElement user) =>
        !(user.TryGetProperty("accountEnabled", out JsonElement enabled) && enabled.ValueKind == JsonValueKind.False)
        && !string.Equals(Text(user, "userType"), "Guest", StringComparison.OrdinalIgnoreCase);

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
