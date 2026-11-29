using System.Net;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Temporal;
using AutoDev.Data.KillSwitches;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;
using Temporalio.Testing;

namespace AutoDev.Activities.Tests.Chat;

/// <summary>Chat activity behavior: idempotency keys, edit in place, re-post, error mapping, DLP and the K2 gate (spec Sections 8.7, 10.4 to 10.6).</summary>
public sealed class ChatActivitiesTests
{
    private readonly TestStores _stores = new();
    private readonly FakeChatChannel _slack = new(ChatPlatform.Slack, Samples.PortalHost);
    private readonly FakeChatChannel _teams = new(ChatPlatform.Teams, Samples.PortalHost);

    private ChatActivities Activities() => new(new ChatChannels([_slack, _teams]), Samples.Composer(), _stores.Writer, _stores.Idempotency, new TestDirectory(),
        _stores.Ledger, _stores.OutboundPosts, new SideEffectGate(_stores.KillSwitches), _stores.Guardrails,
        Options.Create(new ChatOptions { PortalBaseUrl = Samples.Portal, OpsChannel = "C0OPS" }), _stores.Time, NullLogger<ChatActivities>.Instance);

    private static ThreadMessageRequest PrOpened(string eventKey = "pr-opened") =>
        new(TestStores.Tenant, TestStores.CaseId, Samples.SlackThread, ThreadMessageKind.PrOpened, eventKey, [], Pr: new PrRef(new RepoId("ssi", "timekeeping-api"), 1488));

    [Fact]
    public async Task ThreadMessageIsPostedOncePerEventKey()
    {
        ChatActivities chat = Activities();
        ChatMessageRef first = await chat.PostThreadMessageAsync(PrOpened());
        ChatMessageRef second = await chat.PostThreadMessageAsync(PrOpened());
        Assert.Equal(first, second);
        Assert.Single(_slack.Posts);
        Assert.Equal(Samples.SlackThread.Thread, _slack.Posts[0].Thread);
        Assert.Contains(await _stores.Ledger.ReadCaseAsync(TestStores.Tenant, TestStores.CaseId, TestContext.Current.CancellationToken), e => e.Action == "chat.posted");

        // The post is recorded once for SweepOutboundPhi: where it lives and the hash of what was posted, never the text.
        var recorded = await _stores.Posts.ListAsync(TestStores.Tenant, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, 0, 10, TestContext.Current.CancellationToken);
        Data.Outbound.OutboundPost post = Assert.Single(recorded).Post;
        Assert.Equal((TestStores.CaseId, OutboundTarget.ChatPost), (post.CaseId, post.Target));
        Assert.Equal(64, post.ContentSha256.Length);
    }

    [Fact]
    public async Task CaseCardIsEditedInPlaceAndRepostedWhenDeleted()
    {
        ChatActivities chat = Activities();
        var card = new CaseCard(TestStores.Tenant, TestStores.CaseId, CardTypes.Case, Samples.SlackThread, CaseStateName.Received);
        ChatMessageRef posted = await chat.PostCaseCardAsync(card);
        ChatMessageRef edited = await chat.UpdateCaseCardAsync(card with { State = CaseStateName.Triaging });
        Assert.Equal(posted.MessageId, edited.MessageId);
        Assert.Equal(["post", "update"], _slack.Posts.Select(p => p.Operation));

        _slack.Delete(posted.MessageId);
        ChatMessageRef reposted = await chat.UpdateCaseCardAsync(card with { State = CaseStateName.Investigating, Existing = posted });
        Assert.NotEqual(posted.MessageId, reposted.MessageId);
        Assert.Equal("post", _slack.Posts[^1].Operation);
    }

    [Theory]
    [InlineData("invalid_auth", ErrorTypes.ChatAuth, false)]
    [InlineData("token_revoked", ErrorTypes.ChatAuth, false)]
    [InlineData("channel_not_found", ErrorTypes.ChannelNotFound, false)]
    [InlineData("is_archived", ErrorTypes.ChannelArchived, false)]
    [InlineData("not_in_channel", ErrorTypes.NotInChannel, false)]
    [InlineData("message_not_found", ErrorTypes.MessageNotFound, false)]
    [InlineData("ratelimited", ErrorTypes.RateLimited, true)]
    [InlineData("internal_error", ChatErrors.Transient, true)]
    public void SlackErrorCodesMapToTheSpecTypes(string code, string expected, bool retryable)
    {
        ChatDeliveryException e = ChatErrors.FromSlack(code);
        Assert.Equal((expected, retryable), (e.ErrorType, e.Retryable));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, false, ErrorTypes.ChatAuth, false)]
    [InlineData(HttpStatusCode.Forbidden, false, ErrorTypes.NotInChannel, false)]
    [InlineData(HttpStatusCode.NotFound, false, ErrorTypes.ChannelNotFound, false)]
    [InlineData(HttpStatusCode.NotFound, true, ErrorTypes.MessageNotFound, false)]
    [InlineData(HttpStatusCode.Gone, false, ErrorTypes.ChannelArchived, false)]
    [InlineData(HttpStatusCode.TooManyRequests, false, ErrorTypes.RateLimited, true)]
    [InlineData(HttpStatusCode.BadGateway, false, ChatErrors.Transient, true)]
    public void TeamsStatusesMapToTheSpecTypes(HttpStatusCode status, bool addressedActivity, string expected, bool retryable)
    {
        ChatDeliveryException e = ChatErrors.FromTeams(status, addressedActivity);
        Assert.Equal((expected, retryable), (e.ErrorType, e.Retryable));
    }

    [Theory]
    [InlineData(ErrorTypes.ChannelArchived)]
    [InlineData(ErrorTypes.NotInChannel)]
    [InlineData(ErrorTypes.ChatAuth)]
    public async Task NonRetryableChatErrorsSurfaceAsTheirExactType(string errorType)
    {
        _slack.FailNext(new ChatDeliveryException(errorType, false));
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => Activities().PostThreadMessageAsync(PrOpened()));
        Assert.Equal(errorType, failure.ErrorType);
        Assert.True(failure.NonRetryable);
        Assert.Equal(errorType, failure.Message);   // type names only, never text
    }

    [Fact]
    public async Task RateLimitsStayRetryableWithTheNextDelay()
    {
        _slack.FailNext(new ChatDeliveryException(ErrorTypes.RateLimited, true, TimeSpan.FromSeconds(30)));
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => Activities().PostThreadMessageAsync(PrOpened()));
        Assert.False(failure.NonRetryable);
        Assert.Equal(TimeSpan.FromSeconds(30), failure.NextRetryDelay);
    }

    [Fact]
    public async Task OutboundDlpBlocksACardCarryingAnSsn()
    {
        string brief = await WriteBriefAsync("Payroll fails for employee with SSN 123-45-6789 on the export.");
        var card = new CaseCard(TestStores.Tenant, TestStores.CaseId, CardTypes.Case, Samples.SlackThread, CaseStateName.Triaging,
            BriefRef: new ArtifactRef(brief.Split('|')[0], brief.Split('|')[1], "intake.case_brief"));
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => Activities().PostCaseCardAsync(card));
        Assert.Equal(ErrorTypes.DlpBlocked, failure.ErrorType);
        Assert.Empty(_slack.Posts);
    }

    [Fact]
    public async Task ACaseWhoseIntakeHadPhiIsCheckedInAPatientContext()
    {
        // Finding HYG-6: a unit name is a quasi-identifier once the case's intake held PHI.
        string brief = await WriteBriefAsync("ICU night shifts end before they start.");
        var card = new CaseCard(TestStores.Tenant, TestStores.CaseId, CardTypes.Case, Samples.SlackThread, CaseStateName.Triaging,
            BriefRef: new ArtifactRef(brief.Split('|')[0], brief.Split('|')[1], "intake.case_brief"));
        await Activities().PostCaseCardAsync(card);

        await _stores.Guardrails.RecordAsync(new GuardrailEventRequest(TestStores.Tenant, TestStores.CaseId, GuardrailEventType.PhiIn, "raw-1", _stores.Time.GetUtcNow()),
            TestContext.Current.CancellationToken);
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => Activities().UpdateCaseCardAsync(card with { State = CaseStateName.Investigating }));
        Assert.Equal(ErrorTypes.DlpBlocked, failure.ErrorType);
        Assert.Single(_slack.Posts);
    }

    [Fact]
    public async Task K2RefusesWritesButAllowsStatusNotices()
    {
        await _stores.KillSwitches.EngageAsync(new KillSwitchEngagement(PauseLevel.K2, new KillSwitchScope(KillSwitchScopeKind.Tenant, TestStores.Tenant), "drill", _stores.Time.GetUtcNow()), TestContext.Current.CancellationToken);
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => Activities().PostThreadMessageAsync(PrOpened()));
        Assert.Equal(ErrorTypes.KillSwitchEngaged, failure.ErrorType);

        await Activities().PostThreadMessageAsync(PrOpened("paused:1") with { Kind = ThreadMessageKind.Paused });
        Assert.Single(_slack.Posts);
    }

    [Fact]
    public async Task GateCardRecordsItsCopyInsideTheActivityEnvironment()
    {
        var env = new ActivityEnvironment();
        GateCardDelivery delivery = await env.RunAsync(() => Activities().PostGateCardAsync(Samples.PlanGate(Samples.TeamsThread)));
        CardCopy copy = Assert.Single(delivery.Copies);
        Assert.Equal(ChatPlatform.Teams, copy.Platform);
        Assert.Equal(_teams.Posts[0].MessageId, copy.MessageId);
        Assert.Equal("1.5", (string?)_teams.Posts[0].Rendered["version"]);
        PayloadGuard.EnsureWithinLimit(delivery);
    }

    [Fact]
    public async Task PrivateNoticeGoesOnlyToTheRecipient()
    {
        var request = new PrivateNoticeRequest(TestStores.Tenant, TestStores.CaseId, Samples.SlackThread, "oid-dokafor", PrivateNoticeKind.PhiFound, "phi:1");
        await Activities().PostPrivateNoticeAsync(request);
        FakeChatPost post = Assert.Single(_slack.Posts);
        Assert.Equal(("private", "U0OKAFOR"), (post.Operation, post.UserId));
    }

    private async Task<string> WriteBriefAsync(string summary)
    {
        ArtifactRef brief = await _stores.Writer.PutJsonAsync(TestStores.Scope(), "intake.case_brief", "test", new { summary, kind = "bug", severity = "S2", component = "payroll" },
            cancellationToken: TestContext.Current.CancellationToken);
        return $"{brief.Id}|{brief.Sha256}";
    }
}
