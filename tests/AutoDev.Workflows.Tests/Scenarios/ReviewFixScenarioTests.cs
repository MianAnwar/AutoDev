using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace AutoDev.Workflows.Tests.Scenarios;

/// <summary>
/// The 2026-11-28 review findings reproduced end to end on the time-skipping server (SEC-1, SEC-2, WF-1, WF-3 to WF-7).
/// </summary>
public sealed class ReviewFixScenarioTests
{
    private static readonly IReadOnlyList<ActorRole> ApproverRoles = [ActorRole.PlanApprover, ActorRole.TechLead];
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(1500);

    private static Exception Fault(string type) => new ApplicationFailureException("injected", errorType: type, nonRetryable: true);

    private static async Task<StartedCase> ApprovedAsync(CaseHarness h, string caseId)
    {
        StartedCase c = await h.StartCaseAsync(caseId);
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A");
        return c;
    }

    private static async Task<StartedCase> InReviewAsync(CaseHarness h, string caseId)
    {
        StartedCase c = await ApprovedAsync(h, caseId);
        await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.InReview && !s.LeaseHeld, "InReview");
        await h.WaitForNewRunAsync(c);
        return c;
    }

    private static async Task ResumeAsync(CaseHarness h, StartedCase c, PauseCommand pause)
    {
        ResumeRequest both = await h.ResumeRequestAsync(pause, (TestData.PlatformOwner, ActorRole.AiPlatformOwner), (TestData.Security, ActorRole.SecurityChampion));
        await c.Handle.ExecuteUpdateAsync(wf => wf.ResumeAsync(both));
    }

    private static async Task<CaseStatus> StaysAsync(StartedCase c, CaseStateName state)
    {
        await Task.Delay(Settle, TestContext.Current.CancellationToken);
        CaseStatus status = await c.Handle.QueryAsync(wf => wf.GetStatus());
        Assert.Equal(state, status.State);
        return status;
    }

    // SEC-1 / WF-2

    [Fact]
    public async Task A_case_started_without_a_verified_start_message_is_rejected()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        CaseStart start = TestData.Start("AD-2026-004290", await h.NowAsync());
        WorkflowHandle<CaseWorkflow> handle = await h.Client.StartWorkflowAsync((CaseWorkflow wf) => wf.RunAsync(start),
            new WorkflowOptions(start.WorkflowId, TaskQueues.Orchestration));
        CaseOutcome outcome = await handle.GetResultAsync<CaseOutcome>();
        Assert.Equal(CaseStateName.Cancelled, outcome.TerminalState);
        Assert.Contains(h.Scenario.Transitions, t => t.Trigger == "security:no_verified_start");
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.PostCaseCardAsync)));
        Assert.DoesNotContain(h.Scenario.WorkflowIds.Keys, id => id.Contains("/intake/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_forged_snapshot_on_a_fresh_start_is_ignored_and_ledgered()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        DateTimeOffset now = await h.NowAsync();
        // An approved case waiting for its lease, with keys only the attacker holds.
        TrustedKeys forged = new([h.Keys.Forger.ToTrustedKey(now.AddDays(-1), now.AddDays(1))]);
        CaseSnapshot snapshot = States.AwaitingRepoLease().Data with { TrustedKeys = forged, ApprovedAt = now };
        CaseStart start = TestData.Start("AD-2026-004291", now) with { Snapshot = snapshot };
        WorkflowHandle<CaseWorkflow> handle = await h.Client.StartWorkflowAsync((CaseWorkflow wf) => wf.RunAsync(start),
            new WorkflowOptions(start.WorkflowId, TaskQueues.Orchestration));

        Assert.Equal(CaseStateName.Cancelled, (await handle.GetResultAsync<CaseOutcome>()).TerminalState);
        Assert.Contains(h.Scenario.Inputs<LedgerEventInput>(nameof(FakeActivities.AppendLedgerEventAsync)), e => e.Action == "security.snapshot_refused");
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.GetTrustedKeysAsync)));
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.RequestRepoLeaseAsync)));
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.RunImplementerAgentAsync)));
    }

    [Fact]
    public async Task Continue_as_new_keeps_the_snapshot_but_reloads_the_trusted_keys()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        StartedCase c = await InReviewAsync(h, "AD-2026-004292");
        await CaseHarness.WaitUntilAsync(() => Task.FromResult(h.Scenario.Count(nameof(FakeActivities.GetTrustedKeysAsync)) == 2), "keys reloaded");
        h.Scenario.PrLifecycle = PrLifecycle.Merged;
        PrEvent merged = await h.PrEventAsync(c.CaseId, PrEventKind.Merged);
        await c.Handle.SignalAsync(wf => wf.PrEventAsync(merged));
        Assert.Equal(CaseStateName.Completed, (await c.Handle.GetResultAsync<CaseOutcome>()).TerminalState);
    }

    // SEC-2

    [Fact]
    public async Task Approvers_of_different_options_cannot_make_one_quorum()
    {
        var scenario = new Scenario
        {
            Quorum = 2, Kind = "feature", RequiredRoles = [ActorRole.TechLead, ActorRole.ProductOwner],
            RoleSlots = [new RoleSlot([ActorRole.TechLead]), new RoleSlot([ActorRole.ProductOwner])],
        };
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await h.StartCaseAsync("AD-2026-004293");
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.Equal(GateStatus.Open, await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A"));
        await Assert.ThrowsAnyAsync<Exception>(() => h.DecideAsync(gate, TestData.ProductOwner, [ActorRole.ProductOwner], DecisionKind.Approve, "B"));
        // A token minted for option B cannot be submitted as an approval of A either.
        await Assert.ThrowsAnyAsync<Exception>(() => h.DecideAsync(gate, TestData.ProductOwner, [ActorRole.ProductOwner], DecisionKind.Approve, "A",
            tokenOption: "B", updateId: "swapped-option"));
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(gate, TestData.ProductOwner, [ActorRole.ProductOwner], DecisionKind.Approve, "A",
            updateId: "po-approves-a"));
    }

    // WF-1

    [Fact]
    public async Task A_pause_during_PostCaseCard_keeps_the_case_paused()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        TaskCompletionSource card = h.Scenario.Block(nameof(FakeActivities.PostCaseCardAsync));
        StartedCase c = await h.StartCaseAsync("AD-2026-004294");
        await h.WaitForCallsAsync(nameof(FakeActivities.PostCaseCardAsync), 1);
        PauseCommand pause = await h.PauseAsync(c.Handle, PauseLevel.K2);
        await h.WaitForStateAsync(c.Handle, CaseStateName.Paused);
        card.SetResult();

        Assert.Equal(CaseStateName.Received, (await StaysAsync(c, CaseStateName.Paused)).PriorState);
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.StoreRawMessageAsync)));
        await ResumeAsync(h, c, pause);
        await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
    }

    [Fact]
    public async Task A_pause_during_CI_triage_does_not_start_a_revision()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { CiClass = "caused_by_change" });
        StartedCase c = await InReviewAsync(h, "AD-2026-004295");
        TaskCompletionSource summary = h.Scenario.Block(nameof(FakeActivities.BuildCiSummaryAsync));
        h.Scenario.Ci = CiConclusion.Failure;
        h.Scenario.CiRunId = 9001;
        PrEvent pushed = await h.PrEventAsync(c.CaseId, PrEventKind.Synchronized);
        await c.Handle.SignalAsync(wf => wf.PrEventAsync(pushed));
        await h.WaitForCallsAsync(nameof(FakeActivities.BuildCiSummaryAsync), 1);
        PauseCommand pause = await h.PauseAsync(c.Handle, PauseLevel.K2);
        await h.WaitForStateAsync(c.Handle, CaseStateName.Paused);
        summary.SetResult();

        Assert.Equal(CaseStateName.InReview, (await StaysAsync(c, CaseStateName.Paused)).PriorState);
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.RunImplementerAgentAsync)));
        await ResumeAsync(h, c, pause);
        await h.WaitForCallsAsync(nameof(FakeActivities.UpdatePullRequestAsync), 1);  // triaged again after Resume, then repaired
    }

    [Fact]
    public async Task An_approval_that_closes_during_a_pause_is_held_and_the_gate_reopens_on_resume()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        TaskCompletionSource record = h.Scenario.Block(nameof(FakeActivities.WriteGateDecisionAsync));
        StartedCase c = await ApprovedAsync(h, "AD-2026-004296");
        await h.WaitForCallsAsync(nameof(FakeActivities.WriteGateDecisionAsync), 1);
        PauseCommand pause = await h.PauseAsync(c.Handle, PauseLevel.K2);
        await h.WaitForStateAsync(c.Handle, CaseStateName.Paused);
        record.SetResult();

        Assert.Equal(CaseStateName.AwaitingApproval, (await StaysAsync(c, CaseStateName.Paused)).PriorState);
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.RequestRepoLeaseAsync)));
        await ResumeAsync(h, c, pause);
        GateView again = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(again, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A"));
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
    }

    [Fact]
    public async Task A_fault_after_a_pause_keeps_it_paused_so_the_two_person_resume_still_applies()
    {
        var scenario = new Scenario
        {
            ActivityFault = (activity, call) => activity == nameof(FakeActivities.WriteGateDecisionAsync) && call == 1 ? Fault("ArtifactStoreUnavailable") : null,
        };
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        TaskCompletionSource record = h.Scenario.Block(nameof(FakeActivities.WriteGateDecisionAsync));
        StartedCase c = await ApprovedAsync(h, "AD-2026-004297");
        await h.WaitForCallsAsync(nameof(FakeActivities.WriteGateDecisionAsync), 1);
        PauseCommand pause = await h.PauseAsync(c.Handle, PauseLevel.K2);
        await h.WaitForStateAsync(c.Handle, CaseStateName.Paused);
        record.SetResult();

        CaseStatus paused = await StaysAsync(c, CaseStateName.Paused);
        Assert.Null(paused.ParkReason);
        await ResumeAsync(h, c, pause);
        GateView again = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(again, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A"));
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
    }

    // WF-3

    [Fact]
    public async Task A_lease_grant_that_arrives_before_RequestRepoLease_returns_is_accepted()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { GrantBeforeLeaseRequestReturns = true });
        StartedCase c = await ApprovedAsync(h, "AD-2026-004298");
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        Assert.Equal([$"{c.CaseId}:1"], h.Scenario.Inputs<LeaseRequest>(nameof(FakeActivities.RequestRepoLeaseAsync)).Select(r => r.LeaseId));
    }

    // WF-4 (the detached Publish is W2's; this checks that the case records and stops the PR)

    [Fact]
    public async Task Cancel_after_the_PR_opened_records_it_and_stops_it()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        TaskCompletionSource reviewers = h.Scenario.Block(nameof(FakeActivities.RequestReviewersAsync));
        StartedCase c = await ApprovedAsync(h, "AD-2026-004299");
        await h.WaitForCallsAsync(nameof(FakeActivities.RequestReviewersAsync), 1);
        string token = await h.CaseTokenAsync(c.Start.WorkflowId, ActorActions.CaseCancel, TestData.Requester);
        await c.Handle.ExecuteUpdateAsync(wf => wf.CancelAsync(new CaseCommand(token)));
        reviewers.SetResult();

        CaseOutcome outcome = await c.Handle.GetResultAsync<CaseOutcome>();
        Assert.Equal(CaseStateName.Cancelled, outcome.TerminalState);
        Assert.Equal(1488, outcome.Pr?.Number);
        Assert.Contains(h.Scenario.Inputs<PrLabelRequest>(nameof(FakeActivities.AddPrLabelsAsync)), l => l.Labels.Contains(PrLabels.Stopped));
        Assert.Contains(h.Scenario.Inputs<PrCommentRequest>(nameof(FakeActivities.PostPrCommentAsync)), r => r.Kind == PrCommentKind.Stopped);
    }

    // WF-5

    [Fact]
    public async Task A_fault_while_a_gate_is_open_withdraws_it_and_a_retry_reopens_it()
    {
        var scenario = new Scenario
        {
            ActivityFault = (activity, call) => activity == nameof(FakeActivities.CheckBaseDriftAsync) && call == 1 ? Fault("RepoUnavailable") : null,
        };
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await h.StartCaseAsync("AD-2026-004300");
        GateView first = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.SkipAsync(CaseLimits.DriftCheckEvery + TimeSpan.FromHours(1));      // the 24 h drift check fails

        CaseStatus parked = await h.WaitForStateAsync(c.Handle, CaseStateName.Parked);
        Assert.Equal(CaseStateName.AwaitingApproval, parked.PriorState);
        await CaseHarness.WaitUntilAsync(async () => (await h.GateAsync(first.GateId)).Status == GateStatus.Withdrawn, "gate withdrawn");

        string token = await h.CaseTokenAsync(c.Start.WorkflowId, ActorActions.CaseRerun, TestData.Operator, ActorRole.PlatformOnCall);
        await c.Handle.ExecuteUpdateAsync(wf => wf.RerunPhaseAsync(new RerunPhaseRequest(token, PhaseKind.Plan, 1, RerunMode.Retry, "repo_back")));
        GateView second = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.NotEqual(first.GateId, second.GateId);
        Assert.NotEqual(first.Nonce, second.Nonce);
        Assert.Equal(1, second.PlanVersion);
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(second, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A"));
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
    }

    // WF-6 (the race itself cannot be scheduled on the test server; this checks the guard the case uses)

    [Fact]
    public async Task Forwarding_an_answer_to_a_closed_gate_no_longer_fails_the_parent()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(probes: typeof(ClosedGateProbeWorkflow));
        DateTimeOffset now = await h.NowAsync();
        GateSpec Spec(string id) => new()
        {
            GateId = id, CaseId = "AD-2026-004301", Tenant = TestData.Tenant, Kind = GateKind.Clarification, Nonce = "n",
            RequesterOid = TestData.Requester, CaseOwnerOid = TestData.Owner, AllowedDecisions = [DecisionKind.Answer],
            TrustedKeys = h.Keys.Trusted, Calendar = BusinessCalendar.Standard(), Channel = TestData.Channel,
            OpenedAt = now - GateSpec.MaxLifetime - TimeSpan.FromHours(1),                // already past its expiry: it closes at once
        };
        InboxRef answer = TestData.Inbox("Ev0050", now);
        WorkflowOptions Options(string id) => new(id, TaskQueues.Orchestration);

        // Signalling the closed gate directly fails the whole parent, as it would have failed the case.
        GateSpec raw = Spec("probe/raw/gate/1"), guarded = Spec("probe/guarded/gate/1");
        await Assert.ThrowsAsync<Temporalio.Exceptions.WorkflowFailedException>(() => h.Client.ExecuteWorkflowAsync(
            (ClosedGateProbeWorkflow wf) => wf.RunAsync(raw, answer, false), Options("probe/raw")));
        Assert.False(await h.Client.ExecuteWorkflowAsync(
            (ClosedGateProbeWorkflow wf) => wf.RunAsync(guarded, answer, true), Options("probe/guarded")));
    }

    // WF-7

    [Fact]
    public async Task A_failed_revise_read_stays_InReview_and_retries_with_the_next_reconcile()
    {
        var scenario = new Scenario
        {
            ActivityFault = (activity, call) => activity == nameof(FakeActivities.CollectReviewCommentsAsync) && call == 1 ? Fault(ErrorTypes.GitHubNotFound) : null,
        };
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await InReviewAsync(h, "AD-2026-004302");
        PrEvent revise = await h.PrEventAsync(c.CaseId, PrEventKind.ReviseCommand, commentId: 77);
        await c.Handle.SignalAsync(wf => wf.PrEventAsync(revise));
        await h.WaitForCallsAsync(nameof(FakeActivities.CollectReviewCommentsAsync), 1);

        await StaysAsync(c, CaseStateName.InReview);
        await h.SkipAsync(CaseLimits.PrReconcileEvery + TimeSpan.FromMinutes(30));
        await h.WaitForCallsAsync(nameof(FakeActivities.UpdatePullRequestAsync), 1);
        Assert.Equal(2, h.Scenario.Count(nameof(FakeActivities.CollectReviewCommentsAsync)));
    }
}
