using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>Jira writes (spec Sections 2.3 rows 11 and 33, 2.4). Jira is never on the critical path.</summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IJiraActivities
{
    /// <summary>Searches by the case label first; creates a Bug or Story with allowlisted fields only.</summary>
    [Activity(ActivityNames.CreateOrLinkJiraIssue)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Jira), "label AD-yyyy-nnnnnn searched before create")]
    Task<JiraLink> CreateOrLinkJiraIssueAsync(JiraIssueRequest request);

    /// <summary>Transitions at triage, PR open and merge or close.</summary>
    [Activity(ActivityNames.TransitionJiraIssue)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Jira), "no-op when already in the target status")]
    Task TransitionJiraIssueAsync(JiraTransitionRequest request);

    /// <summary>Assigns the issue to a human on escalation or hand-off.</summary>
    [Activity(ActivityNames.AssignJiraIssue)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Jira), "no-op when already assigned")]
    Task AssignJiraIssueAsync(JiraAssignRequest request);

    /// <summary>Adds a templated comment carrying the event key.</summary>
    [Activity(ActivityNames.CommentJiraIssue)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Jira), "comment carries the event key and is searched first")]
    Task CommentJiraIssueAsync(JiraCommentRequest request);

    /// <summary>Opens a privacy ticket or a SEC rotation ticket.</summary>
    [Activity(ActivityNames.OpenPrivacyTicket)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Jira), "(caseId, kind, eventKey)")]
    Task<TicketRef> OpenPrivacyTicketAsync(PrivacyTicketRequest request);
}
