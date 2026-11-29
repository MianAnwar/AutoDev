using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Core;
using AutoDev.Edge.Security.Verification;
using AutoDev.Contracts.Model;
using Microsoft.Extensions.Caching.Memory;

namespace AutoDev.Edge.Security.Identity;

/// <summary>
/// Production directory over the Slack Web API and Microsoft Graph REST (spec Section 8.5), authenticated with the
/// workload identity. Microsoft.Graph is not pinned, so the three Graph calls are plain HTTP.
/// VERIFY(spec §11.2): Graph request shapes (<c>$filter</c> on <c>mail</c>/<c>userPrincipalName</c>, <c>checkMemberGroups</c>
/// with at most 20 IDs per call) and the Slack <c>is_stranger</c> flag on <c>users.info</c>.
/// </summary>
public sealed class GraphActorDirectory(HttpClient http, TokenCredential credential, IMemoryCache cache, DirectoryOptions options, SlackOptions slack)
    : IActorDirectory
{
    private const string GraphScope = "https://graph.microsoft.com/.default";
    private const int MaxGroupsPerCall = 20;

    /// <inheritdoc />
    public async Task<DirectoryResult> ResolveSlackUserAsync(string teamId, string userId, CancellationToken cancellationToken = default)
    {
        string cacheKey = $"slack-user:{teamId}:{userId}";
        if (cache.TryGetValue(cacheKey, out DirectoryResult? cached) && cached is not null) return cached;

        DirectoryResult result = await LookUpSlackUserAsync(teamId, userId, cancellationToken).ConfigureAwait(false);
        if (result.IsResolved) cache.Set(cacheKey, result, options.MappingCacheDuration);
        return result;
    }

    /// <inheritdoc />
    public async Task<DirectoryResult> ResolveEntraUserAsync(string entraOid, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(entraOid, out _)) return DirectoryResult.Rejected("malformed_oid");
        using HttpResponseMessage response = await SendGraphAsync(HttpMethod.Get,
            $"users/{entraOid}?$select=id,accountEnabled,userType", null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return DirectoryResult.Rejected("not_found");
        response.EnsureSuccessStatusCode();
        using JsonDocument user = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        return Eligibility(user.RootElement);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ActorRole>> GetRolesAsync(string entraOid, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<(ActorRole Role, string GroupId)> groups = options.GroupsByRole();
        var member = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string[] chunk in groups.Select(g => g.GroupId).Distinct(StringComparer.OrdinalIgnoreCase).Chunk(MaxGroupsPerCall))
        {
            using HttpResponseMessage response = await SendGraphAsync(HttpMethod.Post, $"users/{entraOid}/checkMemberGroups",
                JsonContent.Create(new { groupIds = chunk }), cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using JsonDocument result = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
            foreach (JsonElement id in result.RootElement.GetProperty("value").EnumerateArray()) member.Add(id.GetString()!);
        }
        return groups.Where(g => member.Contains(g.GroupId)).Select(g => g.Role).Distinct().ToList();
    }

    private async Task<DirectoryResult> LookUpSlackUserAsync(string teamId, string userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(slack.BotToken)) throw new InvalidOperationException("AutoDev:Slack:BotToken is required to resolve Slack users");
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(options.SlackApiBaseUrl, $"users.info?user={Uri.EscapeDataString(userId)}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", slack.BotToken);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using JsonDocument body = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        JsonElement root = body.RootElement;
        if (!root.TryGetProperty("ok", out JsonElement ok) || !ok.GetBoolean() || !root.TryGetProperty("user", out JsonElement user))
            return DirectoryResult.Rejected("slack_lookup_failed");

        if (Flag(user, "deleted")) return DirectoryResult.Rejected("deleted");
        if (Flag(user, "is_bot")) return DirectoryResult.Rejected("bot");
        if (Flag(user, "is_restricted") || Flag(user, "is_ultra_restricted")) return DirectoryResult.Rejected("restricted");
        if (Flag(user, "is_stranger")) return DirectoryResult.Rejected("stranger");
        string? userTeam = Text(user, "team_id");
        bool sameGrid = user.TryGetProperty("enterprise_user", out JsonElement grid) && Text(grid, "enterprise_id") is { } gridId
            && slack.AllowedEnterpriseIds.Contains(gridId, StringComparer.Ordinal);
        if (userTeam != teamId && !sameGrid) return DirectoryResult.Rejected("foreign_team");

        string? email = user.TryGetProperty("profile", out JsonElement profile) ? Text(profile, "email") : null;
        if (string.IsNullOrEmpty(email)) return DirectoryResult.Rejected("no_email");
        return await FindByEmailAsync(email, cancellationToken).ConfigureAwait(false);
    }

    private async Task<DirectoryResult> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        string quoted = email.Replace("'", "''", StringComparison.Ordinal);
        string filter = Uri.EscapeDataString($"mail eq '{quoted}' or userPrincipalName eq '{quoted}'");
        using HttpResponseMessage response = await SendGraphAsync(HttpMethod.Get,
            $"users?$filter={filter}&$select=id,accountEnabled,userType", null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using JsonDocument result = await ReadAsync(response, cancellationToken).ConfigureAwait(false);
        JsonElement[] users = result.RootElement.GetProperty("value").EnumerateArray().ToArray();
        return users.Length switch
        {
            0 => DirectoryResult.Rejected("not_found"),
            1 => Eligibility(users[0]),
            _ => DirectoryResult.Rejected("ambiguous"),
        };
    }

    private static DirectoryResult Eligibility(JsonElement user)
    {
        if (user.TryGetProperty("accountEnabled", out JsonElement enabled) && enabled.ValueKind == JsonValueKind.False)
            return DirectoryResult.Rejected("disabled");
        if (string.Equals(Text(user, "userType"), "Guest", StringComparison.OrdinalIgnoreCase)) return DirectoryResult.Rejected("guest");
        return Text(user, "id") is { } id ? DirectoryResult.Resolved(id) : DirectoryResult.Rejected("not_found");
    }

    private async Task<HttpResponseMessage> SendGraphAsync(HttpMethod method, string relative, HttpContent? content, CancellationToken cancellationToken)
    {
        AccessToken token = await credential.GetTokenAsync(new TokenRequestContext([GraphScope]), cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(method, new Uri(options.GraphBaseUrl, relative)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
