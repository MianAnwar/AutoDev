using System.Text.Json.Serialization;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

// Request and response records of IJiraActivities (spec Sections 2.3 rows 11 and 33, 2.4, 10.4).
// Jira is informed, never consulted: failures set NotificationDebt and never park.
namespace AutoDev.Contracts.Activities;

/// <summary>The case's Jira issue (<c>jira.link</c>).</summary>
public sealed record JiraLink(string IssueKey, string Url, bool Created, ArtifactRef? LinkRef = null);

/// <summary>Input of <c>CreateOrLinkJiraIssue</c>: searched by the case label first; fields from an allowlist only.</summary>
/// <param name="RequesterOid">The requester's Entra object ID, for "on request of &lt;requester&gt;" (Section 8.6). The
/// activity renders it as a Jira mention or UPN through the principal directory; it is an ID, never text or PHI.</param>
public sealed record JiraIssueRequest(
    ArtifactScope Scope,
    string ProjectKey,
    CaseKind Kind,
    ArtifactRef BriefRef,
    bool SecuritySensitive,
    string? Component = null,
    Severity? Severity = null,
    string? RequesterOid = null);

/// <summary>Status transitions at triage, PR open and merge or close.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<JiraTarget>))]
public enum JiraTarget
{
    Triaged,
    InReview,
    Done,
    WontDo,
    Closed,
}

/// <summary>Input of <c>TransitionJiraIssue</c>; a no-op when the issue is already there.</summary>
public sealed record JiraTransitionRequest(string Tenant, string CaseId, string IssueKey, JiraTarget Target, string EventKey);

/// <summary>Input of <c>AssignJiraIssue</c> (escalation or hand-off).</summary>
public sealed record JiraAssignRequest(string Tenant, string CaseId, string IssueKey, string AssigneeOid, string EventKey);

/// <summary>Templated Jira comments ("on request of &lt;requester&gt;").</summary>
[JsonConverter(typeof(JsonStringEnumConverter<JiraCommentKind>))]
public enum JiraCommentKind
{
    ProposalPosted,
    PrOpened,
    Escalated,
    HandedOff,
    Closed,
}

/// <summary>Input of <c>CommentJiraIssue</c>; the comment carries <paramref name="EventKey"/> so a retry finds it.</summary>
/// <param name="RequesterOid">As in <see cref="JiraIssueRequest"/>: "on request of &lt;requester&gt;" (Section 8.6).</param>
public sealed record JiraCommentRequest(
    string Tenant,
    string CaseId,
    string IssueKey,
    JiraCommentKind Kind,
    string EventKey,
    IReadOnlyList<ArtifactRef> Refs,
    PrRef? Pr = null,
    string? RequesterOid = null);

/// <summary>Privacy and security tickets.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PrivacyTicketKind>))]
public enum PrivacyTicketKind
{
    /// <summary>Open until a <c>message_deleted</c> event or an admin deletion is seen.</summary>
    PhiFound,
    /// <summary>A SEC rotation ticket.</summary>
    SecretFound,
    /// <summary>Outbound DLP blocked a write; privacy review.</summary>
    DlpBlocked,
    /// <summary><c>phi.egressed</c>: an incident.</summary>
    PhiEgressed,
}

/// <summary>Input of <c>OpenPrivacyTicket</c>.</summary>
public sealed record PrivacyTicketRequest(string Tenant, string CaseId, PrivacyTicketKind Kind, string EventKey, ArtifactRef? ReportRef = null, ChannelRef? Channel = null);

/// <summary>A ticket in the system of record.</summary>
public sealed record TicketRef(string Key, bool Created);
