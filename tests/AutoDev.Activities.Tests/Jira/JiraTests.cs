using System.Net;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Integrations.Jira;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;

namespace AutoDev.Activities.Tests.Jira;

/// <summary>Jira REST v3 error mapping and the idempotent write rules (spec Sections 10.4 and 10.6).</summary>
public sealed class JiraTests
{
    private readonly TestStores _stores = new();
    private readonly FakeJiraClient _jira = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private JiraActivities Activities() => new(_jira, _stores.Writer, new CardLinks(Samples.Portal), new TestDirectory(), _stores.Ledger, _stores.OutboundPosts,
        new SideEffectGate(_stores.KillSwitches), Options.Create(new JiraOptions { BaseUrl = new Uri("https://jira.example.test/") }), _stores.Time,
        NullLogger<JiraActivities>.Instance);

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, ErrorTypes.JiraBadRequest, false)]
    [InlineData(HttpStatusCode.Unauthorized, ErrorTypes.JiraAuth, false)]
    [InlineData(HttpStatusCode.Forbidden, ErrorTypes.JiraAuth, false)]
    [InlineData(HttpStatusCode.NotFound, ErrorTypes.JiraNotFound, false)]
    [InlineData(HttpStatusCode.TooManyRequests, ErrorTypes.RateLimited, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, JiraRestClient.Transient, true)]
    public async Task RestStatusesMapToTheSpecTypes(HttpStatusCode status, string expected, bool retryable)
    {
        var handler = new StubHttpHandler().On(HttpMethod.Get, "rest/api/3/issue/TK-1", status, "{\"errorMessages\":[\"x\"]}");
        var client = new JiraRestClient(new HttpClient(handler) { BaseAddress = new Uri("https://jira.example.test/") });
        JiraException e = await Assert.ThrowsAsync<JiraException>(() => client.GetIssueAsync("TK-1", Ct));
        Assert.Equal((expected, retryable), (e.ErrorType, e.Retryable));
    }

    [Fact]
    public async Task RestClientSearchesByLabelWithEnhancedSearch()
    {
        var handler = new StubHttpHandler().On(HttpMethod.Post, "rest/api/3/search/jql", HttpStatusCode.OK,
            "{\"issues\":[{\"key\":\"TK-2291\",\"fields\":{\"summary\":\"Overnight shifts\",\"status\":{\"name\":\"Triaged\"}}}]}");
        var client = new JiraRestClient(new HttpClient(handler) { BaseAddress = new Uri("https://jira.example.test/") });
        JiraIssueSummary issue = Assert.Single(await client.SearchByLabelAsync("AD-2026-004211", "TK", Ct));
        Assert.Equal("TK-2291", issue.Key);
        using var body = System.Text.Json.JsonDocument.Parse(handler.Requests[0].Body);
        Assert.Equal("project = \"TK\" AND labels = \"AD-2026-004211\"", body.RootElement.GetProperty("jql").GetString());
    }

    [Fact]
    public async Task IssueIsSearchedByCaseLabelBeforeCreate()
    {
        ArtifactRef brief = await _stores.Writer.PutJsonAsync(TestStores.Scope(), "intake.case_brief", "test",
            new { summary = "Overnight shifts end before they start.", kind = "bug" }, cancellationToken: Ct);
        var request = new JiraIssueRequest(TestStores.Scope(), "TK", CaseKind.Bug, brief, false, "timekeeping-api", Severity.S2);
        JiraLink first = await Activities().CreateOrLinkJiraIssueAsync(request);
        JiraLink second = await Activities().CreateOrLinkJiraIssueAsync(request);
        Assert.Equal((first.IssueKey, true, false), (second.IssueKey, first.Created, second.Created));
        FakeJiraClient.FakeIssue issue = Assert.Single(_jira.Issues);
        Assert.Equal("[AutoDev] Overnight shifts end before they start.", issue.Fields.Summary);
        Assert.Equal(["AD-2026-004211"], issue.Fields.Labels);
        Assert.Single(issue.RemoteLinks);
    }

    [Fact]
    public async Task AnIssueOfACaseWhoseIntakeHadPhiIsCheckedInAPatientContext()
    {
        // Finding HYG-6: a unit name in the summary is a quasi-identifier once the case's intake held PHI.
        ArtifactRef brief = await _stores.Writer.PutJsonAsync(TestStores.Scope(), "intake.case_brief", "test",
            new { summary = "ICU night shifts end before they start.", kind = "bug" }, cancellationToken: Ct);
        await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.PhiIn, "raw-1", _stores.Time.GetUtcNow()), Ct);

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() =>
            Activities().CreateOrLinkJiraIssueAsync(new JiraIssueRequest(TestStores.Scope(), "TK", CaseKind.Bug, brief, false, "timekeeping-api", Severity.S2)));
        Assert.Equal(ErrorTypes.DlpBlocked, failure.ErrorType);
        Assert.Empty(_jira.Issues);
    }

    [Fact]
    public async Task SecuritySensitiveIssuesCarryOnlyMinimalText()
    {
        ArtifactRef brief = await _stores.Writer.PutJsonAsync(TestStores.Scope(), "intake.case_brief", "test", new { summary = "Auth bypass via token reuse" }, cancellationToken: Ct);
        await Activities().CreateOrLinkJiraIssueAsync(new JiraIssueRequest(TestStores.Scope(), "SEC", CaseKind.Bug, brief, true));
        Assert.Equal("[AutoDev] Security report AD-2026-004211", Assert.Single(_jira.Issues).Fields.Summary);
    }

    [Fact]
    public async Task TransitionAndCommentAreIdempotent()
    {
        string key = await _jira.CreateIssueAsync(new JiraNewIssue("TK", "Bug", "x", Adf.Doc(), ["AD-2026-004211"]), Ct);
        var transition = new JiraTransitionRequest(TestStores.Tenant, TestStores.CaseId, key, JiraTarget.InReview, "pr-open");
        await Activities().TransitionJiraIssueAsync(transition);
        await Activities().TransitionJiraIssueAsync(transition);
        Assert.Equal("In Review", (await _jira.GetIssueAsync(key, Ct)).Status);

        var comment = new JiraCommentRequest(TestStores.Tenant, TestStores.CaseId, key, JiraCommentKind.PrOpened, "pr-opened", [], new PrRef(new RepoId("ssi", "timekeeping-api"), 1488));
        await Activities().CommentJiraIssueAsync(comment);
        await Activities().CommentJiraIssueAsync(comment);
        string body = Assert.Single(Assert.Single(_jira.Issues).Comments);
        Assert.Contains("[autodev:AD-2026-004211:pr-opened]", body, StringComparison.Ordinal);
        Assert.Contains("On request of the requester", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NonRetryableJiraErrorsSurfaceAsTheirType()
    {
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() =>
            Activities().TransitionJiraIssueAsync(new JiraTransitionRequest(TestStores.Tenant, TestStores.CaseId, "TK-404", JiraTarget.Done, "close")));
        Assert.Equal((ErrorTypes.JiraNotFound, true), (failure.ErrorType, failure.NonRetryable));
    }

    [Fact]
    public async Task PrivacyTicketIsOpenedOncePerEvent()
    {
        var request = new PrivacyTicketRequest(TestStores.Tenant, TestStores.CaseId, PrivacyTicketKind.PhiFound, "phi:1", Channel: Samples.SlackThread);
        TicketRef first = await Activities().OpenPrivacyTicketAsync(request);
        TicketRef second = await Activities().OpenPrivacyTicketAsync(request);
        Assert.Equal((first.Key, true, false), (second.Key, first.Created, second.Created));
        Assert.StartsWith("PRIV-", first.Key, StringComparison.Ordinal);
    }
}
