using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AutoDev.Activities.Integrations.Artifacts;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Integrations.Ingest;
using AutoDev.Activities.Integrations.Ops;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;
using AutoDev.Data.Ledger;
using AutoDev.GitHubApps.Directory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Integrations.Jira;

/// <summary>
/// Jira writes (spec Sections 2.3 rows 11 and 33, 6.4, 6.5, 10.4 to 10.6). Allowlisted fields only (summary, component,
/// severity, links built by code), label <c>AD-yyyy-nnnnnn</c> searched before create, comments carrying their event key,
/// outbound DLP on every write, the K2 gate, and every write ledgered. Jira is informed, never consulted.
/// </summary>
public sealed partial class JiraActivities(
    IJiraClient jira,
    ArtifactWriter artifacts,
    CardLinks links,
    IPrincipalDirectory directory,
    ILedgerStore ledger,
    OutboundPosts posts,
    SideEffectGate gate,
    IOptions<JiraOptions> options,
    TimeProvider time,
    ILogger<JiraActivities> logger) : IJiraActivities
{
    private const string Actor = "autodev-integrations";

    /// <inheritdoc />
    public Task<JiraLink> CreateOrLinkJiraIssueAsync(JiraIssueRequest request) => GuardAsync(async ct =>
    {
        ArtifactScope scope = request.Scope;
        await gate.EnsureAllowedAsync(scope.Tenant, null, null, false, ct);
        string label = IdempotencyKeys.JiraLabel(scope.CaseId);
        IReadOnlyList<JiraIssueSummary> existing = await jira.SearchByLabelAsync(label, request.ProjectKey, ct);
        bool created = existing.Count == 0;
        string key = existing.FirstOrDefault()?.Key ?? await CreateAsync(request, label, ct);
        if (created) await jira.AddRemoteLinkAsync(key, links.Case(scope.CaseId).Url, $"AutoDev case {scope.CaseId}", ct);

        string url = new Uri(options.Value.BaseUrl ?? new Uri("https://jira.invalid/"), $"browse/{key}").AbsoluteUri;
        ArtifactRef linkRef = await artifacts.PutJsonAsync(scope, ArtifactTypes.JiraLink, "CreateOrLinkJiraIssue", new { issueKey = key, url, created }, [request.BriefRef], cancellationToken: ct);
        await AppendAsync(scope.Tenant, scope.CaseId, $"jira:link:{key}", created ? "jira.issue.created" : "jira.issue.linked", key, ct);
        logger.JiraLinked(scope.CaseId, key, created);
        return new JiraLink(key, url, created, linkRef);
    });

    /// <inheritdoc />
    public Task TransitionJiraIssueAsync(JiraTransitionRequest request) => GuardAsync(async ct =>
    {
        await gate.EnsureAllowedAsync(request.Tenant, null, null, false, ct);
        string target = options.Value.StatusNames.TryGetValue(request.Target, out string? name) ? name : request.Target.ToString();
        (string status, _) = await jira.GetIssueAsync(request.IssueKey, ct);
        if (string.Equals(status, target, StringComparison.OrdinalIgnoreCase)) return true;
        JiraTransition transition = (await jira.GetTransitionsAsync(request.IssueKey, ct))
            .FirstOrDefault(t => string.Equals(t.ToStatus, target, StringComparison.OrdinalIgnoreCase))
            ?? throw new JiraException(ErrorTypes.JiraBadRequest, false);
        await jira.TransitionAsync(request.IssueKey, transition.Id, ct);
        await AppendAsync(request.Tenant, request.CaseId, $"jira:transition:{request.EventKey}", "jira.issue.transitioned", request.IssueKey, ct);
        return true;
    });

    /// <inheritdoc />
    public Task AssignJiraIssueAsync(JiraAssignRequest request) => GuardAsync(async ct =>
    {
        await gate.EnsureAllowedAsync(request.Tenant, null, null, false, ct);
        string accountId = (await directory.FindAsync(request.AssigneeOid, ct))?.JiraAccountId ?? throw new JiraException(ErrorTypes.JiraBadRequest, false);
        (_, string? assignee) = await jira.GetIssueAsync(request.IssueKey, ct);
        if (assignee == accountId) return true;
        await jira.AssignAsync(request.IssueKey, accountId, ct);
        await AppendAsync(request.Tenant, request.CaseId, $"jira:assign:{request.EventKey}", "jira.issue.assigned", request.IssueKey, ct);
        return true;
    });

    /// <inheritdoc />
    public Task CommentJiraIssueAsync(JiraCommentRequest request) => GuardAsync(async ct =>
    {
        await gate.EnsureAllowedAsync(request.Tenant, null, request.Pr?.Repo, false, ct);
        string marker = Marker(request.CaseId, request.EventKey);
        if ((await jira.ListCommentBodiesAsync(request.IssueKey, ct)).Any(b => b.Contains(marker, StringComparison.Ordinal))) return true;
        string text = request.Kind switch
        {
            JiraCommentKind.ProposalPosted => "AutoDev (AI) posted a plan for approval in the case thread.",
            JiraCommentKind.PrOpened => request.Pr is { } pr ? $"AutoDev (AI) opened draft PR #{pr.Number} on {pr.Repo.FullName()}. A human reviews and merges." : "AutoDev (AI) opened a draft PR.",
            JiraCommentKind.Escalated => "AutoDev (AI) escalated this case to the case owner.",
            JiraCommentKind.HandedOff => "AutoDev (AI) handed this case off to a human.",
            JiraCommentKind.Closed => "AutoDev (AI) closed this case.",
            _ => throw new ArgumentOutOfRangeException(nameof(request), request.Kind, null),
        };
        // Spec Section 8.6: Jira comments say "on request of <requester>".
        JsonObject body = Adf.Doc(
            Adf.Paragraph([Adf.Text(text + " "), .. await OnRequestOfAsync(request.RequesterOid, request.CaseId, ct)]),
            Adf.Paragraph(Adf.Link("Audit trail", links.Case(request.CaseId).Url)),
            Adf.Paragraph(Adf.Text(marker)));
        await EnsureCleanAsync(request.Tenant, request.CaseId, text, ct);
        await jira.AddCommentAsync(request.IssueKey, body, ct);
        // Comments are templates only, so there is no source artifact; the comment is located by its marker.
        await posts.RecordAsync(request.Tenant, request.CaseId, $"jira:comment:{request.EventKey}", OutboundTarget.JiraWrite,
            $"jira:{request.IssueKey}/comment/{request.EventKey}", body.ToJsonString(), null, ct);
        await AppendAsync(request.Tenant, request.CaseId, $"jira:comment:{request.EventKey}", "jira.comment.added", request.IssueKey, ct);
        return true;
    });

    /// <inheritdoc />
    public Task<TicketRef> OpenPrivacyTicketAsync(PrivacyTicketRequest request) => GuardAsync(async ct =>
    {
        // Privacy and security tickets are safety notices: they are not refused under K2.
        string label = $"autodev-ticket-{LedgerHasher.Sha256Hex($"{request.CaseId}|{request.Kind}|{request.EventKey}")[..16]}";
        string project = request.Kind == PrivacyTicketKind.SecretFound ? options.Value.SecurityProjectKey : options.Value.PrivacyProjectKey;
        if ((await jira.SearchByLabelAsync(label, project, ct)).FirstOrDefault() is { } existing) return new TicketRef(existing.Key, false);

        // Metadata only: kind, case, artifact IDs and the channel key. Never the text that triggered the ticket.
        JsonObject description = Adf.Doc(
            Adf.Paragraph(Adf.Text($"Kind: {request.Kind}. Case: {request.CaseId}. Report artifact: {request.ReportRef?.Id ?? "none"}. Channel: {request.Channel?.ThreadKey() ?? "n/a"}.")),
            Adf.Paragraph(Adf.Link("Audit trail", links.Case(request.CaseId).Url)));
        string key = await jira.CreateIssueAsync(new JiraNewIssue(project, "Task", $"[AutoDev] {request.Kind} on case {request.CaseId}", description,
            [label, IdempotencyKeys.JiraLabel(request.CaseId)], null, options.Value.SecurityLevelId), ct);
        await AppendAsync(request.Tenant, request.CaseId, $"jira:ticket:{label}", "privacy.ticket_opened", key, ct);
        await posts.RecordAsync(request.Tenant, request.CaseId, $"jira:ticket:{label}", OutboundTarget.JiraWrite, $"jira:{key}", description.ToJsonString(), null, ct);
        logger.PrivacyTicketOpened(request.CaseId, key, request.Kind.ToString());
        return new TicketRef(key, true);
    });

    private async Task<string> CreateAsync(JiraIssueRequest request, string label, CancellationToken ct)
    {
        string caseId = request.Scope.CaseId;
        string summary;
        if (request.SecuritySensitive)
        {
            summary = $"[AutoDev] Security report {caseId}";   // minimal text for security-sensitive cases (Section 6.5)
        }
        else
        {
            using JsonDocument brief = await artifacts.ReadJsonAsync(request.BriefRef, ct);
            string text = CardComposer.DropSentencesWithPhiTokens(BriefFields.From(brief.RootElement).Summary ?? "");
            summary = "[AutoDev] " + (text.Length == 0 ? caseId : ChatText.Neutralize(text, 200).ReplaceLineEndings(" "));
        }
        var facts = new List<string> { $"Case {caseId}" };
        if (request.Severity is { } severity) facts.Add($"Severity {severity}");
        if (request.Component is { } component) facts.Add($"Component {component}");
        await EnsureCleanAsync(request.Scope.Tenant, caseId, summary + "\n" + string.Join('\n', facts), ct);
        JsonObject description = Adf.Doc(
            Adf.Paragraph([Adf.Text("Created by AutoDev (AI). " + string.Join(". ", facts) + ". "), .. await OnRequestOfAsync(request.RequesterOid, caseId, ct)]),
            Adf.Paragraph(Adf.Link("Audit trail", links.Case(caseId).Url)));
        string key = await jira.CreateIssueAsync(new JiraNewIssue(request.ProjectKey, request.Kind == CaseKind.Feature ? "Story" : "Bug", summary, description, [label],
            request.SecuritySensitive ? null : request.Component, request.SecuritySensitive ? options.Value.SecurityLevelId : null), ct);
        await posts.RecordAsync(request.Scope.Tenant, caseId, $"jira:issue:{label}", OutboundTarget.JiraWrite, $"jira:{key}",
            summary + "\n" + description.ToJsonString(), request.BriefRef, ct);
        return key;
    }

    // The requester is a directory value (a mention, else the UPN), never request text; unknown or absent keeps the neutral wording.
    private async Task<JsonObject[]> OnRequestOfAsync(string? requesterOid, string caseId, CancellationToken ct)
    {
        PrincipalRecord? requester = requesterOid is null ? null : await directory.FindAsync(requesterOid, ct);
        if (requester?.JiraAccountId is { } accountId && AccountId().IsMatch(accountId)) return [Adf.Text("On request of "), Adf.Mention(accountId), Adf.Text(".")];
        if (requester?.Upn is { Length: > 0 } upn) return [Adf.Text($"On request of {upn}.")];
        return [Adf.Text($"On request of the requester of case {caseId}.")];
    }

    [GeneratedRegex("^[A-Za-z0-9:_-]{1,128}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AccountId();

    private async Task EnsureCleanAsync(string tenant, string caseId, string text, CancellationToken ct)
    {
        bool casePhi = await ledger.CaseHadPhiAsync(tenant, caseId, ct);
        if (OutboundDlp.BlockingTypes(OutboundTarget.JiraWrite, text, casePhi).Count > 0) throw ActivityFailures.NonRetryable(ErrorTypes.DlpBlocked);
    }

    private static string Marker(string caseId, string eventKey) => $"[autodev:{caseId}:{eventKey}]";

    private static async Task<T> GuardAsync<T>(Func<CancellationToken, Task<T>> body)
    {
        try
        {
            return await body(ActivityFailures.Token);
        }
        catch (JiraException e)
        {
            throw e.Retryable ? ActivityFailures.Retryable(e.ErrorType, e.RetryAfter) : ActivityFailures.NonRetryable(e.ErrorType);
        }
    }

    private Task<LedgerReceipt> AppendAsync(string tenant, string caseId, string eventKey, string action, string objectRef, CancellationToken ct) =>
        ledger.AppendAsync(new LedgerEventInput(tenant, caseId, eventKey, ActorKind.System, Actor, action, objectRef, null, null, null, null, time.GetUtcNow()), ct);
}
