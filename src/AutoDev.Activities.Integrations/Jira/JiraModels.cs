using System.Text.Json.Nodes;

// Plain records exchanged with IJiraClient (Jira Cloud REST v3).
namespace AutoDev.Activities.Integrations.Jira;

/// <summary>An issue to create; <paramref name="Description"/> is an Atlassian Document Format document.</summary>
public sealed record JiraNewIssue(string ProjectKey, string IssueType, string Summary, JsonObject Description, IReadOnlyList<string> Labels,
    string? Component = null, string? SecurityLevelId = null);

/// <summary>An issue found by search.</summary>
public sealed record JiraIssueSummary(string Key, string Summary, string Status);

/// <summary>A workflow transition available on an issue.</summary>
public sealed record JiraTransition(string Id, string ToStatus);

/// <summary>A failed Jira call with its Section 10.6 error type.</summary>
public sealed class JiraException(string errorType, bool retryable, TimeSpan? retryAfter = null) : Exception(errorType)
{
    /// <summary><c>JiraBadRequest</c>, <c>JiraAuth</c>, <c>JiraNotFound</c>, or a retryable code.</summary>
    public string ErrorType { get; } = errorType;

    /// <summary>False for the non-retryable types.</summary>
    public bool Retryable { get; } = retryable;

    /// <summary>The <c>Retry-After</c> hint of a 429.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
