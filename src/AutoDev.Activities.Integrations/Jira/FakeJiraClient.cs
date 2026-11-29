using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace AutoDev.Activities.Integrations.Jira;

/// <summary>An in-memory Jira for Local mode and tests: issues, labels, a fixed workflow, comments and remote links.</summary>
public sealed class FakeJiraClient : IJiraClient
{
    private readonly ConcurrentDictionary<string, FakeIssue> _issues = new(StringComparer.Ordinal);
    private int _next = 100;

    /// <summary>A stored issue.</summary>
    public sealed record FakeIssue(string Key, JiraNewIssue Fields)
    {
        public string Status { get; set; } = "To Do";
        public string? Assignee { get; set; }
        public List<string> Comments { get; } = [];
        public List<Uri> RemoteLinks { get; } = [];
    }

    /// <summary>Every issue, for assertions.</summary>
    public IReadOnlyCollection<FakeIssue> Issues => [.. _issues.Values];

    /// <summary>The statuses every issue can move to.</summary>
    public IReadOnlyList<string> Workflow { get; init; } = ["Triaged", "In Review", "Done", "Won't Do", "Closed"];

    /// <inheritdoc />
    public Task<IReadOnlyList<JiraIssueSummary>> SearchByLabelAsync(string label, string? projectKey, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<JiraIssueSummary>>(_issues.Values
            .Where(i => i.Fields.Labels.Contains(label) && (projectKey is null || i.Fields.ProjectKey == projectKey))
            .Select(Summary).ToList());

    /// <inheritdoc />
    public Task<IReadOnlyList<JiraIssueSummary>> SearchTextAsync(string projectKey, string terms, int max, CancellationToken cancellationToken = default)
    {
        string[] words = terms.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Task.FromResult<IReadOnlyList<JiraIssueSummary>>(_issues.Values
            .Where(i => i.Fields.ProjectKey == projectKey && i.Status is not ("Done" or "Closed" or "Won't Do")
                && words.Any(w => i.Fields.Summary.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(max).Select(Summary).ToList());
    }

    /// <inheritdoc />
    public Task<string> CreateIssueAsync(JiraNewIssue issue, CancellationToken cancellationToken = default)
    {
        string key = $"{issue.ProjectKey}-{Interlocked.Increment(ref _next)}";
        _issues[key] = new FakeIssue(key, issue);
        return Task.FromResult(key);
    }

    /// <inheritdoc />
    public Task<(string Status, string? AssigneeAccountId)> GetIssueAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult((Get(key).Status, Get(key).Assignee));

    /// <inheritdoc />
    public Task<IReadOnlyList<JiraTransition>> GetTransitionsAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<JiraTransition>>(Workflow.Where(s => s != Get(key).Status).Select(s => new JiraTransition($"t-{s}", s)).ToList());

    /// <inheritdoc />
    public Task TransitionAsync(string key, string transitionId, CancellationToken cancellationToken = default)
    {
        Get(key).Status = transitionId.StartsWith("t-", StringComparison.Ordinal) ? transitionId[2..] : throw new JiraException(Contracts.ErrorTypes.JiraBadRequest, false);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AssignAsync(string key, string accountId, CancellationToken cancellationToken = default)
    {
        Get(key).Assignee = accountId;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ListCommentBodiesAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([.. Get(key).Comments]);

    /// <inheritdoc />
    public Task AddCommentAsync(string key, JsonObject body, CancellationToken cancellationToken = default)
    {
        lock (_issues) Get(key).Comments.Add(body.ToJsonString());
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task AddRemoteLinkAsync(string key, Uri url, string title, CancellationToken cancellationToken = default)
    {
        lock (_issues) Get(key).RemoteLinks.Add(url);
        return Task.CompletedTask;
    }

    private FakeIssue Get(string key) => _issues.TryGetValue(key, out FakeIssue? issue) ? issue : throw new JiraException(Contracts.ErrorTypes.JiraNotFound, false);

    private static JiraIssueSummary Summary(FakeIssue i) => new(i.Key, i.Fields.Summary, i.Status);
}
