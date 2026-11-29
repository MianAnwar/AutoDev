using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Client;

namespace AutoDev.Workflows.Tests.Scenarios;

/// <summary>Human waits of spec Sections 4.4 to 4.6: clarification, duplicates, request changes, quorum, expiry, pause during a gate.</summary>
public sealed class IntakeAndApprovalTests
{
    private static readonly IReadOnlyList<ActorRole> ApproverRoles = [ActorRole.PlanApprover, ActorRole.TechLead];

    [Fact]
    public async Task Clarification_answer_goes_to_the_gate_and_intake_a2_reads_it()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { ClarifyRounds = 1 });
        StartedCase c = await h.StartCaseAsync("AD-2026-004219");
        GateView clarification = await h.WaitForGateAsync(c.Handle, GateKind.Clarification);

        InboxRef answer = TestData.Inbox("Ev0002", await h.NowAsync());
        InboundMessage reply = await h.SignedMessageAsync(c.Start, answer, InboundMessageKind.ThreadReply);
        await c.Handle.ExecuteUpdateAsync(wf => wf.RegisterMessageAsync(reply), new WorkflowUpdateOptions(reply.InboxId));

        await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.Equal(GateStatus.Answered, (await h.GateAsync(clarification.GateId)).Status);
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == "case/AD-2026-004219/intake/a2");
        // The answer passes StoreRawMessage in the a2 scope before intake reads it (RedactAndScan and the screen run there).
        Assert.Contains(h.Scenario.Inputs<StoreRawMessageRequest>(nameof(FakeActivities.StoreRawMessageAsync)),
            r => r.Inbox.InboxId == answer.InboxId && r.Scope.AttemptLabel == "a2");
        Assert.Equal(1, (await c.Handle.QueryAsync(wf => wf.GetStatus())).ClarificationRound);

        string cancel = await h.CaseTokenAsync(c.Start.WorkflowId, ActorActions.CaseCancel, TestData.Requester);
        await c.Handle.ExecuteUpdateAsync(wf => wf.CancelAsync(new CaseCommand(cancel, null)));
        Assert.Equal(CaseStateName.Cancelled, (await c.Handle.GetResultAsync<CaseOutcome>()).TerminalState);
    }

    [Fact]
    public async Task A_thread_reply_that_starts_a_case_is_handled_like_a_new_thread_root()
    {
        // G4 question 3: the dispatcher starts a case with a ThreadReply when the thread has none yet.
        await using CaseHarness h = await CaseHarness.StartAsync();
        StartedCase c = await h.StartCaseAsync("AD-2026-004218", kind: InboundMessageKind.ThreadReply);
        Assert.Equal(CaseStateName.Received, c.Ack.State);
        await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);

        // Intake read it exactly once, as the first message; it was not queued again as a pending reply.
        StoreRawMessageRequest stored = Assert.Single(h.Scenario.Inputs<StoreRawMessageRequest>(nameof(FakeActivities.StoreRawMessageAsync)));
        Assert.Equal(c.Start.InboxRef.InboxId, stored.Inbox.InboxId);
        Assert.Equal(HumanTextKind.FirstMessage, Assert.Single(h.Scenario.Inputs<RedactionRequest>(nameof(FakeActivities.RedactAndScanAsync))).Kind);
        Assert.Equal(0, (await c.Handle.QueryAsync(wf => wf.GetStatus())).PendingMessages);
    }

    [Fact]
    public async Task Requester_confirms_a_duplicate()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { DuplicateConfidence = 0.95 });
        StartedCase c = await h.StartCaseAsync("AD-2026-004220");
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.DuplicateConfirmation);
        Assert.Equal(GateStatus.Decided, await h.DecideAsync(gate, TestData.Requester, [ActorRole.Requester], DecisionKind.ConfirmDuplicate));
        Assert.Equal(CaseStateName.Duplicate, (await c.Handle.GetResultAsync<CaseOutcome>()).TerminalState);
        Assert.Contains(h.Scenario.Inputs<ThreadMessageRequest>(nameof(FakeActivities.PostThreadMessageAsync)), m => m.Kind == ThreadMessageKind.Duplicate);
    }

    [Fact]
    public async Task Request_changes_replans_v2_and_old_cards_go_stale()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        StartedCase c = await h.StartCaseAsync("AD-2026-004221");
        GateView v1 = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        InboxRef comment = TestData.Inbox("Ev0003", await h.NowAsync());
        Assert.Equal(GateStatus.ChangesRequested, await h.DecideAsync(v1, TestData.Approver, ApproverRoles, DecisionKind.RequestChanges, comment: comment));

        await h.WaitForAsync(c.Handle, s => s.PlanVersion == 2 && s.OpenGateKind == GateKind.PlanApproval, "plan v2 gate");
        GateView v2 = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.Equal(2, v2.PlanVersion);
        // A click bound to the v1 digest is rejected by the validator and never reaches history.
        await Assert.ThrowsAnyAsync<Exception>(() => h.DecideAsync(v2, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A", planSha256: v1.PlanSha256));
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(v2, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A"));
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);

        // The comment passed IngestHumanText and reached Planning v2 as a redacted artifact, screened before use.
        Assert.Contains(h.Scenario.Inputs<IngestHumanTextRequest>(nameof(FakeActivities.IngestHumanTextAsync)), r => r.Inbox.InboxId == comment.InboxId);
        Assert.Contains(h.Scenario.Calls, call => call.WorkflowId == "case/AD-2026-004221/plan/v2" && call.Input is LlmStepInput { Step: "content-safety-screen" });
    }

    [Fact]
    public async Task Two_approver_quorum_needs_distinct_people_in_both_role_slots()
    {
        var scenario = new Scenario
        {
            Quorum = 2,
            RequiredRoles = [ActorRole.TechLead, ActorRole.ProductOwner],
            RoleSlots = [new RoleSlot([ActorRole.TechLead]), new RoleSlot([ActorRole.ProductOwner])],
            Kind = "feature",
        };
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await h.StartCaseAsync("AD-2026-004227");
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);

        Assert.Equal(GateStatus.Open, await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A"));
        // A redelivery with the same update ID returns the first result; a second vote under another ID is rejected.
        Assert.Equal(GateStatus.Open, await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A"));
        await Assert.ThrowsAnyAsync<Exception>(() => h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A", updateId: "second-click"));
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(gate, TestData.ProductOwner, [ActorRole.ProductOwner], DecisionKind.Approve, "A"));
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        Assert.Contains(h.Scenario.Calls, call => call.Activity == nameof(FakeActivities.RunImpactAnalystAgentAsync));
        Assert.DoesNotContain(h.Scenario.Calls, call => call.Activity == nameof(FakeActivities.RunReproducerAgentAsync));   // feature mode
    }

    [Fact]
    public async Task Unanswered_approval_sends_the_ladder_on_business_time_then_goes_Stale()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        StartedCase c = await h.StartCaseAsync("AD-2026-004230");
        await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);

        await h.SkipWhileAsync(c.Handle, CaseStateName.AwaitingApproval);       // through the ladder to the 5-business-day expiry
        CaseOutcome outcome = await c.Handle.GetResultAsync<CaseOutcome>();
        Assert.Equal(CaseStateName.Stale, outcome.TerminalState);
        DateTimeOffset opened = h.Scenario.Inputs<GateSpecRequest>(nameof(FakeActivities.SnapshotGateSpecAsync)).Single().OpenedAt;
        BusinessCalendar calendar = BusinessCalendar.Standard();
        DateTimeOffset first = calendar.AddBusinessTime(opened, TimeSpan.FromHours(4));
        DateTimeOffset second = calendar.AddBusinessTime(first, TimeSpan.FromHours(4));
        DateTimeOffset third = calendar.AddBusinessTime(second, TimeSpan.FromHours(8));
        DateTimeOffset[] sent = [.. h.Scenario.Reminders.Select(r => r.At)];
        Assert.Equal(3, sent.Length);
        foreach ((DateTimeOffset expected, DateTimeOffset actual) in new[] { first, second, third }.Zip(sent))
            Assert.InRange(actual - expected, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        Assert.Equal([ReminderAudience.Thread, ReminderAudience.TeamChannel, ReminderAudience.EngineeringManager],
            h.Scenario.Reminders.Select(r => r.Request.Rung.Audience));
    }

    [Fact]
    public async Task Kill_switch_pause_withdraws_the_open_gate_and_resume_reopens_it()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        StartedCase c = await h.StartCaseAsync("AD-2026-004231");
        GateView first = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);

        PauseCommand pause = await h.PauseAsync(c.Handle, PauseLevel.K2);
        CaseStatus paused = await h.WaitForStateAsync(c.Handle, CaseStateName.Paused);
        Assert.Equal(CaseStateName.AwaitingApproval, paused.PriorState);
        await CaseHarness.WaitUntilAsync(async () => (await h.GateAsync(first.GateId)).Status == GateStatus.Withdrawn, "gate withdrawn");

        ResumeRequest resume = await h.ResumeRequestAsync(pause, (TestData.PlatformOwner, ActorRole.AiPlatformOwner), (TestData.Security, ActorRole.SecurityChampion));
        await c.Handle.ExecuteUpdateAsync(wf => wf.ResumeAsync(resume));
        GateView second = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.NotEqual(first.GateId, second.GateId);
        Assert.NotEqual(first.Nonce, second.Nonce);
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(second, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A"));
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
    }
}
