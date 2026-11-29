using System.Text.Json.Nodes;

namespace AutoDev.Activities.Integrations.Jira;

/// <summary>The Jira operations AutoDev uses (spec Sections 2.3 rows 11 and 33, 10.4). Jira is informed, never consulted.</summary>
public interface IJiraClient
{
    /// <summary>Issues carrying <paramref name="label"/>, optionally limited to a project.</summary>
    Task<IReadOnlyList<JiraIssueSummary>> SearchByLabelAsync(string label, string? projectKey, CancellationToken cancellationToken = default);

    /// <summary>Open issues whose text matches <paramref name="terms"/> (duplicate candidates).</summary>
    Task<IReadOnlyList<JiraIssueSummary>> SearchTextAsync(string projectKey, string terms, int max, CancellationToken cancellationToken = default);

    /// <summary>Creates an issue and returns its key.</summary>
    Task<string> CreateIssueAsync(JiraNewIssue issue, CancellationToken cancellationToken = default);

    /// <summary>The issue's status name and assignee account ID.</summary>
    Task<(string Status, string? AssigneeAccountId)> GetIssueAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>The transitions available now.</summary>
    Task<IReadOnlyList<JiraTransition>> GetTransitionsAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Performs a transition.</summary>
    Task TransitionAsync(string key, string transitionId, CancellationToken cancellationToken = default);

    /// <summary>Assigns the issue.</summary>
    Task AssignAsync(string key, string accountId, CancellationToken cancellationToken = default);

    /// <summary>The raw ADF JSON of every comment, for marker search.</summary>
    Task<IReadOnlyList<string>> ListCommentBodiesAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Adds a comment (ADF).</summary>
    Task AddCommentAsync(string key, JsonObject body, CancellationToken cancellationToken = default);

    /// <summary>Adds a remote link (portal case, PR).</summary>
    Task AddRemoteLinkAsync(string key, Uri url, string title, CancellationToken cancellationToken = default);
}
