using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>What a GitHub webhook reported about the case's PR. Webhooks are hints; <c>FetchPrState</c> decides.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PrEventKind>))]
public enum PrEventKind
{
    Opened,
    Synchronized,
    ReviewSubmitted,
    ReviewComment,
    IssueComment,
    /// <summary>A <c>/autodev revise</c> comment; re-read by ID before use (Section 8.5).</summary>
    ReviseCommand,
    Closed,
    Merged,
    Reopened,
}
