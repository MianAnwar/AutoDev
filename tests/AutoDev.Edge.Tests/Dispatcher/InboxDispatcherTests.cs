using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Contracts.Temporal;
using AutoDev.Data.Cases;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Dispatcher;
using AutoDev.Dispatcher.Relay;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Temporal;
using AutoDev.Edge.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Temporalio.Api.Enums.V1;

namespace AutoDev.Edge.Tests.Dispatcher;

/// <summary>
/// Thread-to-case mapping, the update-with-start request shape, signed hints, the PR-to-case index, actor tokens in their own
/// column, the shared failure back-off and poison-row parking (spec Sections 3.3, 4.2, 4.6, 10.4 and 10.5), against a fake
/// Temporal seam.
/// </summary>
public sealed class InboxDispatcherTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);
    private const string RequesterOid = "0b1c2d3e-0000-4000-8000-0000000000aa";

    private readonly FakeTimeProvider _time = new(Now);
    private readonly FakeEdgeWorkflowClient _temporal = new();
    private readonly InMemoryInboxStore _inbox = new();
    private readonly InMemoryCaseThreadStore _threads = new();
    private readonly InMemoryCaseReadModel _cases = new();
    private readonly InMemoryKillSwitchStore _switches = new();
    private readonly EcdsaTokenSigner _envelopeKey = EcdsaTokenSigner.Generate("dispatcher-test", KeyPurpose.SignalEnvelope);
    private readonly InboxDispatcher _dispatcher;

    public InboxDispatcherTests()
    {
        var directory = new InMemoryActorDirectory(new DirectoryOptions
        {
            LocalSlackUsers = { [$"{TestSlack.TeamId}:{TestSlack.UserId}"] = RequesterOid },
        });
        _dispatcher = new InboxDispatcher(_temporal, _threads, _cases, new IntakeGate(_switches), directory, _envelopeKey,
            new DispatcherOptions { Tenant = "ssi-core" }, _time);
    }

    private TrustedKeys EnvelopeKeys => new([_envelopeKey.ToTrustedKey(Now.AddHours(-1), Now.AddDays(1))]);

    [Fact]
    public async Task The_first_message_starts_the_case_with_the_exact_update_with_start_shape()
    {
        InboxEntry entry = await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1");
        var outcome = await _dispatcher.DispatchAsync(entry, TestContext.Current.CancellationToken);

        Assert.Equal(DispatchStatus.Dispatched, outcome.Status);
        Assert.Equal("AD-2026-000001", outcome.CaseId);
        CaseUpdateWithStart request = Assert.Single(_temporal.Registered);
        Assert.Equal("CaseWorkflow", request.WorkflowType);
        Assert.Equal("case/AD-2026-000001", request.WorkflowId);
        Assert.Equal("autodev.orchestration", request.TaskQueue);
        Assert.Equal(WorkflowIdReusePolicy.RejectDuplicate, request.IdReusePolicy);
        Assert.Equal(WorkflowIdConflictPolicy.UseExisting, request.IdConflictPolicy);
        Assert.Equal("RegisterMessage", request.UpdateName);
        Assert.Equal("slack:T0TEST:Ev1", request.UpdateId);
        Assert.Equal(InboundMessageKind.FirstMessage, request.Message.Kind);
        Assert.Equal(RequesterOid, request.Start.RequesterOid);
        Assert.Equal("slack:T0TEST/C0CASES/100.1", request.Start.ThreadKey);
        Assert.Equal(entry.Row.ToRef(), request.Message.InboxRef);
        Assert.Equal(EnvelopeCheck.Valid, SignalEnvelopes.Verify(request.Message, EnvelopeKeys, Now));
        PayloadGuard.EnsureWithinLimit(request.Start);
        PayloadGuard.EnsureWithinLimit(request.Message);
    }

    [Fact]
    public void The_temporal_options_carry_the_policies_and_the_update_id()
    {
        var start = new CaseStart("ssi-core", "AD-2026-000009", new ChannelRef(ChatPlatform.Slack, "T", "C", "1.2"),
            new InboxRef("slack:T:Ev9", "slack", "blob", new string('c', 64), Now), RequesterOid, Now);
        var message = new InboundMessage("AD-2026-000009", start.ThreadKey, start.InboxRef, InboundMessageKind.FirstMessage, Now);
        var options = TemporalEdgeWorkflowClient.ToOptions(CaseUpdateWithStart.RegisterMessage(start, message));

        Assert.Equal("slack:T:Ev9", options.Id);
        Assert.Equal("CaseWorkflow", options.StartWorkflowOperation!.Workflow);
        Assert.Equal("case/AD-2026-000009", options.StartWorkflowOperation.Options.Id);
        Assert.Equal("autodev.orchestration", options.StartWorkflowOperation.Options.TaskQueue);
        Assert.Equal(WorkflowIdReusePolicy.RejectDuplicate, options.StartWorkflowOperation.Options.IdReusePolicy);
        Assert.Equal(WorkflowIdConflictPolicy.UseExisting, options.StartWorkflowOperation.Options.IdConflictPolicy);
    }

    [Fact]
    public async Task A_reply_in_the_same_thread_goes_to_the_same_case()
    {
        await _dispatcher.DispatchAsync(await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1"), TestContext.Current.CancellationToken);
        var outcome = await _dispatcher.DispatchAsync(await AddChatAsync("slack:T0TEST:Ev2", thread: "100.1"), TestContext.Current.CancellationToken);

        Assert.Equal("AD-2026-000001", outcome.CaseId);
        Assert.Equal(InboundMessageKind.ThreadReply, _temporal.Registered[1].Message.Kind);
    }

    [Fact]
    public async Task Reopen_starts_a_new_case_with_reopen_of_and_a_retry_does_not_allocate_another()
    {
        await _dispatcher.DispatchAsync(await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1"), TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));
        InboxEntry reopen = await AddChatAsync("slack:T0TEST:Ev2", thread: "100.1", command: ChatCommands.Reopen);
        var first = await _dispatcher.DispatchAsync(reopen, TestContext.Current.CancellationToken);
        var retry = await _dispatcher.DispatchAsync(reopen, TestContext.Current.CancellationToken);

        Assert.Equal("AD-2026-000002", first.CaseId);
        Assert.Equal("AD-2026-000002", retry.CaseId);
        Assert.Equal("AD-2026-000001", _temporal.Registered[1].Start.ReopenOf);
        Assert.Equal(InboundMessageKind.FirstMessage, _temporal.Registered[1].Message.Kind);
    }

    [Fact]
    public async Task Each_reopen_message_allocates_its_own_case_and_a_redelivery_keeps_it()
    {
        await _dispatcher.DispatchAsync(await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1"), TestContext.Current.CancellationToken);
        // Both reopen rows arrive before either is relayed: the old CreatedAt heuristic merged the second into the first.
        InboxEntry first = await AddChatAsync("slack:T0TEST:Ev2", thread: "100.1", command: ChatCommands.Reopen);
        InboxEntry second = await AddChatAsync("slack:T0TEST:Ev3", thread: "100.1", command: ChatCommands.Reopen);
        _time.Advance(TimeSpan.FromMinutes(1));

        var a = await _dispatcher.DispatchAsync(first, TestContext.Current.CancellationToken);
        var b = await _dispatcher.DispatchAsync(second, TestContext.Current.CancellationToken);
        var again = await _dispatcher.DispatchAsync(first, TestContext.Current.CancellationToken);

        Assert.Equal("AD-2026-000002", a.CaseId);
        Assert.Equal("AD-2026-000003", b.CaseId);
        Assert.Equal("AD-2026-000002", again.CaseId);
        Assert.Equal("AD-2026-000002", _temporal.Registered[2].Start.ReopenOf);
    }

    [Fact]
    public async Task An_unknown_sender_is_dropped()
    {
        var outcome = await _dispatcher.DispatchAsync(await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1", sender: "U0NOBODY"), TestContext.Current.CancellationToken);
        Assert.Equal(DispatchStatus.Dropped, outcome.Status);
        Assert.Equal("sender_not_found", outcome.Code);
        Assert.Empty(_temporal.Registered);
    }

    [Fact]
    public async Task K1_defers_new_cases_but_not_replies_to_existing_ones()
    {
        await _dispatcher.DispatchAsync(await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1"), TestContext.Current.CancellationToken);
        await _switches.EngageAsync(new KillSwitchEngagement(PauseLevel.K1, KillSwitchScope.Global, "drill", Now), TestContext.Current.CancellationToken);

        var newCase = await _dispatcher.DispatchAsync(await AddChatAsync("slack:T0TEST:Ev2", thread: "200.1"), TestContext.Current.CancellationToken);
        var reply = await _dispatcher.DispatchAsync(await AddChatAsync("slack:T0TEST:Ev3", thread: "100.1"), TestContext.Current.CancellationToken);

        Assert.Equal(DispatchStatus.Deferred, newCase.Status);
        Assert.Equal(DispatchStatus.Dispatched, reply.Status);
    }

    [Fact]
    public async Task A_gate_click_becomes_submit_decision_with_the_spec_update_id()
    {
        string token = await MintAsync();
        var outcome = await _dispatcher.DispatchAsync(await AddAsync("slack-int:T0TEST:1:a:2:U", ClickRouting(), token: new(token, Now.AddMinutes(5))),
            TestContext.Current.CancellationToken);

        Assert.Equal(DispatchStatus.Dispatched, outcome.Status);
        (string gateId, GateDecisionRequest request, string updateId) = Assert.Single(_temporal.Decisions);
        Assert.Equal(TestSlack.Card.GateId, gateId);
        Assert.Equal($"{TestSlack.Card.GateId}:{RequesterOid}:{TestSlack.Card.Nonce}", updateId);
        Assert.Equal(token, request.ActorToken);
        Assert.Equal(new CardCopy(ChatPlatform.Slack, TestSlack.Channel, TestSlack.CardTs), request.Card);
        Assert.Null(request.CommentRef);
    }

    [Fact]
    public async Task A_gate_click_passes_the_card_option_and_never_invents_acknowledgements_or_a_cap()
    {
        string token = await MintAsync();
        await _dispatcher.DispatchAsync(await AddAsync("slack-int:T0TEST:1:a:3:U", ClickRouting(), token: new(token, Now.AddMinutes(5))),
            TestContext.Current.CancellationToken);

        // Chat cards carry no acknowledgement or cap (those gates are decided in the portal), so a chat Approve never claims them.
        GateDecisionRequest request = Assert.Single(_temporal.Decisions).Request;
        Assert.Equal(TestSlack.Card.Option, request.Option);
        Assert.False(request.OverlapAcknowledged);
        Assert.False(request.QuarantineAcknowledged);
        Assert.Null(request.NewCapUsd);
    }

    [Fact]
    public async Task A_click_without_a_token_is_dropped_with_the_signer_reason()
    {
        var routing = new InboxRouting { Kind = InboxRoutingKinds.GateDecision, Card = TestSlack.Card, SignerRejection = "identity_rejected" };
        var outcome = await _dispatcher.DispatchAsync(await AddAsync("slack-int:T0TEST:1:a:3:U", routing), TestContext.Current.CancellationToken);
        Assert.Equal("signer_identity_rejected", outcome.Code);
        Assert.Empty(_temporal.Decisions);
    }

    [Fact]
    public async Task The_token_is_kept_out_of_the_routing_json_and_cleared_once_dispatched()
    {
        string token = await MintAsync();
        await AddAsync("slack-int:T0TEST:1:a:4:U", ClickRouting(), token: new(token, Now.AddMinutes(5)));
        var relay = new InboxRelayService(_inbox, _dispatcher, new DispatcherOptions { Tenant = "ssi-core" }, _time, NullLogger<InboxRelayService>.Instance);

        InboxEntry? before = await _inbox.GetAsync("slack-int:T0TEST:1:a:4:U", TestContext.Current.CancellationToken);
        Assert.DoesNotContain(token, before!.Row.RoutingJson, StringComparison.Ordinal);
        Assert.DoesNotContain("actorToken", before.Row.RoutingJson, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await relay.RunOnceAsync(CancellationToken.None));

        InboxEntry? after = await _inbox.GetAsync("slack-int:T0TEST:1:a:4:U", TestContext.Current.CancellationToken);
        Assert.Equal(InboxStatus.Dispatched, after!.Status);
        Assert.Null(after.Row.ActorToken);
    }

    [Fact]
    public async Task The_relay_purges_expired_tokens_so_a_late_click_is_dropped()
    {
        _temporal.Fault = new InvalidOperationException("boom");
        await AddAsync("slack-int:T0TEST:1:a:5:U", ClickRouting(), token: new(await MintAsync(), Now.AddMinutes(5)));
        var relay = new InboxRelayService(_inbox, _dispatcher, new DispatcherOptions { Tenant = "ssi-core", LeaseFor = TimeSpan.FromMinutes(1) }, _time,
            NullLogger<InboxRelayService>.Instance);

        await relay.RunOnceAsync(CancellationToken.None); // fails once; the token is still live
        Assert.NotNull((await _inbox.GetAsync("slack-int:T0TEST:1:a:5:U", TestContext.Current.CancellationToken))!.Row.ActorToken);

        _temporal.Fault = null;
        _time.Advance(TimeSpan.FromMinutes(6));
        await relay.RunOnceAsync(CancellationToken.None); // purge first, then the retry finds no token

        InboxEntry? entry = await _inbox.GetAsync("slack-int:T0TEST:1:a:5:U", TestContext.Current.CancellationToken);
        Assert.Null(entry!.Row.ActorToken);
        Assert.Equal(InboxStatus.Dispatched, entry.Status); // dropped rows are closed against the card's case
        Assert.Equal(TestSlack.Card.CaseId, entry.CaseId);
        Assert.Equal(1, entry.Attempts);
        Assert.Empty(_temporal.Decisions);
    }

    [Fact]
    public async Task A_pr_webhook_becomes_a_dispatcher_signed_pr_event_hint()
    {
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.GitHubPr, GitHubEvent = "pull_request", GitHubAction = "closed", Merged = true, Repo = "ssi/timekeeping-api",
            PrNumber = 17, HeadRef = "autodev/AD-2026-000007/v1", HeadSha = new string('b', 40),
        };
        var outcome = await _dispatcher.DispatchAsync(await AddAsync("gh:d-1", routing, source: "github"), TestContext.Current.CancellationToken);

        Assert.Equal("AD-2026-000007", outcome.CaseId);
        (string caseId, string signal, ISignedMessage message) = Assert.Single(_temporal.Signals);
        Assert.Equal("AD-2026-000007", caseId);
        Assert.Equal(WorkflowMessages.Case.PrEvent, signal);
        PrEvent hint = Assert.IsType<PrEvent>(message);
        Assert.Equal(PrEventKind.Merged, hint.Kind);
        Assert.Equal("d-1", hint.DeliveryId);
        Assert.Equal(EnvelopeCheck.Valid, SignalEnvelopes.Verify(hint, EnvelopeKeys, Now));
    }

    [Fact]
    public async Task A_pr_comment_without_a_head_branch_finds_its_case_through_the_pr_index()
    {
        var status = new CaseStatus
        {
            CaseId = "AD-2026-000042", Tenant = "ssi-core", State = CaseStateName.InReview, Pr = new PrRef(new RepoId("ssi", "timekeeping-api"), 17),
        };
        await _cases.UpsertAsync(status, Now, TestContext.Current.CancellationToken);
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.GitHubPr, GitHubEvent = "issue_comment", GitHubAction = "created", Repo = "Your-Org/Timekeeping-API", PrNumber = 17,
            CommentId = 55, SenderLogin = "reviewer",
        };
        var outcome = await _dispatcher.DispatchAsync(await AddAsync("gh:d-3", routing, source: "github"), TestContext.Current.CancellationToken);

        Assert.Equal(DispatchStatus.Dispatched, outcome.Status);
        Assert.Equal("AD-2026-000042", outcome.CaseId);
        Assert.Equal(PrEventKind.ReviseCommand, Assert.IsType<PrEvent>(Assert.Single(_temporal.Signals).Message).Kind);
    }

    [Theory]
    [InlineData(18, "ssi/timekeeping-api", "no_case")]
    [InlineData(17, "not-a-repo", "malformed_routing")]
    public async Task A_pr_comment_of_an_unknown_pr_or_a_malformed_repo_is_dropped(int number, string repo, string code)
    {
        await _cases.UpsertAsync(new CaseStatus
        {
            CaseId = "AD-2026-000042", Tenant = "ssi-core", State = CaseStateName.InReview, Pr = new PrRef(new RepoId("ssi", "timekeeping-api"), 17),
        }, Now, TestContext.Current.CancellationToken);
        var routing = new InboxRouting { Kind = InboxRoutingKinds.GitHubPr, GitHubEvent = "issue_comment", GitHubAction = "created", Repo = repo, PrNumber = number };
        var outcome = await _dispatcher.DispatchAsync(await AddAsync("gh:d-4", routing, source: "github"), TestContext.Current.CancellationToken);

        Assert.Equal(DispatchStatus.Dropped, outcome.Status);
        Assert.Equal(code, outcome.Code);
        Assert.Empty(_temporal.Signals);
    }

    [Fact]
    public async Task A_ci_webhook_becomes_a_signed_ci_event_hint()
    {
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.GitHubCi, GitHubEvent = "workflow_run", Repo = "ssi/timekeeping-api", HeadRef = "autodev/AD-2026-000007/v2",
            HeadSha = new string('e', 40), RunId = 991, WorkflowName = "ci", Conclusion = "failure",
        };
        await _dispatcher.DispatchAsync(await AddAsync("gh:d-2", routing, source: "github"), TestContext.Current.CancellationToken);

        CiEvent hint = Assert.IsType<CiEvent>(Assert.Single(_temporal.Signals).Message);
        Assert.Equal(CiConclusion.Failure, hint.Conclusion);
        Assert.Equal(991, hint.RunId);
        Assert.Equal(EnvelopeCheck.Valid, SignalEnvelopes.Verify(hint, EnvelopeKeys, Now));
    }

    [Fact]
    public async Task A_row_that_keeps_failing_is_parked_after_ten_attempts()
    {
        _temporal.Fault = new InvalidOperationException("boom");
        await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1");
        var options = new DispatcherOptions { Tenant = "ssi-core", LeaseFor = TimeSpan.FromSeconds(30) };
        var relay = new InboxRelayService(_inbox, _dispatcher, options, _time, NullLogger<InboxRelayService>.Instance);

        for (int i = 0; i < 10; i++)
        {
            await relay.RunOnceAsync(CancellationToken.None);
            _time.Advance(TimeSpan.FromSeconds(31));
        }

        InboxEntry? entry = await _inbox.GetAsync("slack:T0TEST:Ev1", TestContext.Current.CancellationToken);
        Assert.Equal(InboxStatus.Parked, entry!.Status);
        Assert.Equal(10, entry.Attempts);
        Assert.Equal(nameof(InvalidOperationException), entry.LastErrorCode);
    }

    [Fact]
    public async Task A_failed_row_backs_off_in_the_store_so_another_replica_does_not_retry_it_early()
    {
        _temporal.Fault = new InvalidOperationException("boom");
        await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1");
        var options = new DispatcherOptions { Tenant = "ssi-core", LeaseFor = TimeSpan.FromSeconds(30) };
        var replicaA = new InboxRelayService(_inbox, _dispatcher, options, _time, NullLogger<InboxRelayService>.Instance);
        var replicaB = new InboxRelayService(_inbox, _dispatcher, options, _time, NullLogger<InboxRelayService>.Instance);

        Assert.Equal(1, await replicaA.RunOnceAsync(CancellationToken.None));
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, await replicaB.RunOnceAsync(CancellationToken.None));
        _time.Advance(TimeSpan.FromSeconds(21));
        Assert.Equal(1, await replicaB.RunOnceAsync(CancellationToken.None));

        Assert.Equal(2, (await _inbox.GetAsync("slack:T0TEST:Ev1", TestContext.Current.CancellationToken))!.Attempts);
    }

    [Fact]
    public async Task A_dependency_outage_does_not_spend_the_rows_attempts()
    {
        _temporal.Fault = new HttpRequestException("graph down");
        await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1");
        var relay = new InboxRelayService(_inbox, _dispatcher, new DispatcherOptions { Tenant = "ssi-core", LeaseFor = TimeSpan.FromSeconds(30) }, _time,
            NullLogger<InboxRelayService>.Instance);

        Assert.Equal(-1, await relay.RunOnceAsync(CancellationToken.None));
        InboxEntry? entry = await _inbox.GetAsync("slack:T0TEST:Ev1", TestContext.Current.CancellationToken);
        Assert.Equal(InboxStatus.Pending, entry!.Status);
        Assert.Equal(0, entry.Attempts);
    }

    [Fact]
    public async Task A_relayed_row_is_marked_dispatched_to_its_case()
    {
        await AddChatAsync("slack:T0TEST:Ev1", thread: "100.1");
        var relay = new InboxRelayService(_inbox, _dispatcher, new DispatcherOptions { Tenant = "ssi-core" }, _time, NullLogger<InboxRelayService>.Instance);

        Assert.Equal(1, await relay.RunOnceAsync(CancellationToken.None));
        InboxEntry? entry = await _inbox.GetAsync("slack:T0TEST:Ev1", TestContext.Current.CancellationToken);
        Assert.Equal(InboxStatus.Dispatched, entry!.Status);
        Assert.Equal("AD-2026-000001", entry.CaseId);
    }

    private Task<InboxEntry> AddChatAsync(string key, string thread, string sender = TestSlack.UserId, string? command = null) =>
        AddAsync(key, new InboxRouting
        {
            Kind = InboxRoutingKinds.ChatMessage, Platform = ChatPlatform.Slack, Workspace = TestSlack.TeamId, Channel = TestSlack.Channel,
            Thread = thread, MessageId = thread, SenderId = sender, Command = command,
        });

    private static InboxRouting ClickRouting() => new()
    {
        Kind = InboxRoutingKinds.GateDecision, Platform = ChatPlatform.Slack, Workspace = TestSlack.TeamId, Channel = TestSlack.Channel,
        MessageId = TestSlack.CardTs, SenderId = TestSlack.UserId, Card = TestSlack.Card,
    };

    private static async Task<string> MintAsync()
    {
        using EcdsaTokenSigner actorKey = EcdsaTokenSigner.Generate("signer", KeyPurpose.ActorToken);
        return await VerifiedActorToken.CreateAsync(new VerifiedActor(RequesterOid, [ActorRole.PlanApprover], ActorActions.GateDecide,
            TestSlack.Card.GateId, TestSlack.Card.Nonce, new string('d', 64), IdentitySource.Slack, Now, Now.AddMinutes(5), null, [], [], actorKey.KeyId,
            "tok_1", Decision: TestSlack.Card.Decision), actorKey, TestContext.Current.CancellationToken);
    }

    private async Task<InboxEntry> AddAsync(string key, InboxRouting routing, string source = "slack", InboxActorToken? token = null)
    {
        DateTimeOffset at = _time.GetUtcNow();
        var row = new InboxRow(key, source, $"autodev-artifacts-ssi-core/restricted/dev/inbox/{source}/{key}.raw", new string('f', 64), at,
            routing.ToJson(), at + IdempotencyKeys.RetentionFor(key), ActorToken: token);
        Assert.True(await _inbox.TryInsertAsync(row));
        return (await _inbox.GetAsync(key))!;
    }

    public void Dispose() => _envelopeKey.Dispose();
}
