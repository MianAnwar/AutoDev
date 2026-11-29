using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoDev.Contracts;

namespace AutoDev.Activities.Integrations.Jira;

/// <summary>
/// Jira Cloud REST v3 over <see cref="HttpClient"/> (spec Section 3.1). Authentication is added by
/// <see cref="JiraAuthHandler"/> and transient-fault handling by the resilience pipeline registered with the client.
/// Status codes map to the Section 10.6 types: 400 <c>JiraBadRequest</c>, 401 and 403 <c>JiraAuth</c>, 404
/// <c>JiraNotFound</c>; 429 and 5xx stay retryable.
/// </summary>
public sealed class JiraRestClient(HttpClient http) : IJiraClient
{
    /// <summary>The retryable type for 429 and 5xx.</summary>
    public const string Transient = "JiraUnavailable";

    /// <inheritdoc />
    public Task<IReadOnlyList<JiraIssueSummary>> SearchByLabelAsync(string label, string? projectKey, CancellationToken cancellationToken = default) =>
        SearchAsync((projectKey is null ? "" : $"project = \"{Quote(projectKey)}\" AND ") + $"labels = \"{Quote(label)}\"", 10, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<JiraIssueSummary>> SearchTextAsync(string projectKey, string terms, int max, CancellationToken cancellationToken = default) =>
        SearchAsync($"project = \"{Quote(projectKey)}\" AND statusCategory != Done AND text ~ \"{Quote(terms)}\" ORDER BY updated DESC", max, cancellationToken);

    /// <inheritdoc />
    public async Task<string> CreateIssueAsync(JiraNewIssue issue, CancellationToken cancellationToken = default)
    {
        var fields = new JsonObject
        {
            ["project"] = new JsonObject { ["key"] = issue.ProjectKey },
            ["issuetype"] = new JsonObject { ["name"] = issue.IssueType },
            ["summary"] = issue.Summary,
            ["description"] = issue.Description,
            ["labels"] = new JsonArray([.. issue.Labels.Select(l => (JsonNode)l)]),
        };
        if (issue.Component is not null) fields["components"] = new JsonArray(new JsonObject { ["name"] = issue.Component });
        if (issue.SecurityLevelId is not null) fields["security"] = new JsonObject { ["id"] = issue.SecurityLevelId };
        JsonElement created = await SendAsync(HttpMethod.Post, "rest/api/3/issue", new JsonObject { ["fields"] = fields }, cancellationToken);
        return created.GetProperty("key").GetString()!;
    }

    /// <inheritdoc />
    public async Task<(string Status, string? AssigneeAccountId)> GetIssueAsync(string key, CancellationToken cancellationToken = default)
    {
        JsonElement issue = await SendAsync(HttpMethod.Get, $"rest/api/3/issue/{Uri.EscapeDataString(key)}?fields=status,assignee", null, cancellationToken);
        JsonElement fields = issue.GetProperty("fields");
        string status = fields.GetProperty("status").GetProperty("name").GetString() ?? "";
        string? assignee = fields.TryGetProperty("assignee", out JsonElement a) && a.ValueKind == JsonValueKind.Object ? a.GetProperty("accountId").GetString() : null;
        return (status, assignee);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<JiraTransition>> GetTransitionsAsync(string key, CancellationToken cancellationToken = default)
    {
        JsonElement body = await SendAsync(HttpMethod.Get, $"rest/api/3/issue/{Uri.EscapeDataString(key)}/transitions", null, cancellationToken);
        return body.GetProperty("transitions").EnumerateArray()
            .Select(t => new JiraTransition(t.GetProperty("id").GetString()!, t.GetProperty("to").GetProperty("name").GetString() ?? "")).ToList();
    }

    /// <inheritdoc />
    public Task TransitionAsync(string key, string transitionId, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, $"rest/api/3/issue/{Uri.EscapeDataString(key)}/transitions", new JsonObject { ["transition"] = new JsonObject { ["id"] = transitionId } }, cancellationToken);

    /// <inheritdoc />
    public Task AssignAsync(string key, string accountId, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Put, $"rest/api/3/issue/{Uri.EscapeDataString(key)}/assignee", new JsonObject { ["accountId"] = accountId }, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ListCommentBodiesAsync(string key, CancellationToken cancellationToken = default)
    {
        JsonElement body = await SendAsync(HttpMethod.Get, $"rest/api/3/issue/{Uri.EscapeDataString(key)}/comment?maxResults=100&orderBy=-created", null, cancellationToken);
        return body.GetProperty("comments").EnumerateArray().Select(c => c.GetProperty("body").GetRawText()).ToList();
    }

    /// <inheritdoc />
    public Task AddCommentAsync(string key, JsonObject body, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, $"rest/api/3/issue/{Uri.EscapeDataString(key)}/comment", new JsonObject { ["body"] = body }, cancellationToken);

    /// <inheritdoc />
    public Task AddRemoteLinkAsync(string key, Uri url, string title, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, $"rest/api/3/issue/{Uri.EscapeDataString(key)}/remotelink",
            new JsonObject { ["globalId"] = url.AbsoluteUri, ["object"] = new JsonObject { ["url"] = url.AbsoluteUri, ["title"] = title } }, cancellationToken);

    private async Task<IReadOnlyList<JiraIssueSummary>> SearchAsync(string jql, int max, CancellationToken cancellationToken)
    {
        // VERIFY(spec §3.1): /rest/api/3/search/jql (enhanced search) replaces the deprecated /rest/api/3/search on Jira Cloud.
        JsonElement body = await SendAsync(HttpMethod.Post, "rest/api/3/search/jql",
            new JsonObject { ["jql"] = jql, ["maxResults"] = max, ["fields"] = new JsonArray("summary", "status") }, cancellationToken);
        return body.GetProperty("issues").EnumerateArray().Select(i =>
        {
            JsonElement fields = i.GetProperty("fields");
            return new JiraIssueSummary(i.GetProperty("key").GetString()!, fields.TryGetProperty("summary", out JsonElement s) ? s.GetString() ?? "" : "",
                fields.TryGetProperty("status", out JsonElement st) ? st.GetProperty("name").GetString() ?? "" : "");
        }).ToList();
    }

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode) throw Map(response);
        if (response.StatusCode == HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0) return default;
        using JsonDocument document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return document.RootElement.Clone();
    }

    /// <summary>The exception for a failed response (Section 10.6).</summary>
    public static JiraException Map(HttpResponseMessage response) => response.StatusCode switch
    {
        HttpStatusCode.BadRequest => new JiraException(ErrorTypes.JiraBadRequest, false),
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new JiraException(ErrorTypes.JiraAuth, false),
        HttpStatusCode.NotFound => new JiraException(ErrorTypes.JiraNotFound, false),
        HttpStatusCode.TooManyRequests => new JiraException(ErrorTypes.RateLimited, true, response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30)),
        _ => new JiraException(Transient, true),
    };

    private static string Quote(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
