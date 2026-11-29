using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Coordination;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Exceptions;

namespace AutoDev.Workflows.Tests.Scenarios;

/// <summary>Pause and resume, lease loss, and parking (spec Sections 4.4, 8.7, 10.2 and 10.5).</summary>
public sealed class InterruptionTests
{
    private static readonly IReadOnlyList<ActorRole> ApproverRoles = [ActorRole.PlanApprover, ActorRole.TechLead];

    private static async Task<StartedCase> ApprovedAsync(CaseHarness h, string caseId)
    {
        StartedCase c = await h.StartCaseAsync(caseId);
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A");
        return c;
    }

    [Fact]
    public async Task K2_pause_mid_implementation_releases_everything_and_needs_two_person_resume()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { BlockFirstImplementer = new TaskCompletionSource() });
        StartedCase c = await ApprovedAsync(h, "AD-2026-004246");
        await h.WaitForCallsAsync(nameof(FakeActivities.RunImplementerAgentAsync), 1);

        PauseCommand pause = await h.PauseAsync(c.Handle, PauseLevel.K2);
        CaseStatus paused = await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.Paused && !s.LeaseHeld, "paused without a lease");
        Assert.Equal(CaseStateName.Implementing, paused.PriorState);
        await h.WaitForCallsAsync(nameof(FakeActivities.ReleaseSandboxAsync), 1);
        Assert.Contains(h.Scenario.Inputs<LeaseRelease>(nameof(FakeActivities.ReleaseRepoLeaseAsync)), r => r.LeaseId == "AD-2026-004246:1");

        // One assertion is not enough from K2 upward: the validator rejects it before it reaches history.
        ResumeRequest apoOnly = await h.ResumeRequestAsync(pause, (TestData.PlatformOwner, ActorRole.AiPlatformOwner));
        await Assert.ThrowsAnyAsync<Exception>(() => c.Handle.ExecuteUpdateAsync(wf => wf.ResumeAsync(apoOnly)));
        ResumeRequest both = await h.ResumeRequestAsync(pause, (TestData.PlatformOwner, ActorRole.AiPlatformOwner), (TestData.Security, ActorRole.SecurityChampion));
        await c.Handle.ExecuteUpdateAsync(wf => wf.ResumeAsync(both));

        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        h.Scenario.BlockFirstImplementer!.SetResult();
        // The interrupted phase re-ran from its inputs as a1.r1 under a new lease; it does not count toward the bound.
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == "case/AD-2026-004246/implement/a1.r1");
        Assert.Contains(h.Scenario.Inputs<LeaseRequest>(nameof(FakeActivities.RequestRepoLeaseAsync)), r => r.LeaseId == "AD-2026-004246:2");
        Assert.Contains(CaseStateName.Paused, h.Scenario.States());
    }

    [Fact]
    public async Task Lease_lost_mid_implementation_reacquires_and_reruns_the_phase()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { BlockFirstImplementer = new TaskCompletionSource() });
        StartedCase c = await ApprovedAsync(h, "AD-2026-004247");
        await h.WaitForCallsAsync(nameof(FakeActivities.RunImplementerAgentAsync), 1);

        // The coordinator revokes the lease: it frees the paths and signals a signed LeaseLost.
        string coordinator = WorkflowIds.RepoCoordinator(TestData.Repo);
        LeaseRelease revoke = new(coordinator, "AD-2026-004247:1", KeepSoftClaim: false);
        await h.Client.GetWorkflowHandle<RepoCoordinatorWorkflow>(coordinator).SignalAsync(wf => wf.ReleaseAsync(revoke));
        DateTimeOffset now = await h.NowAsync();
        LeaseLost lost = new(coordinator, "AD-2026-004247:1", c.Start.WorkflowId, LeaseLostReason.Revoked, now);
        lost = lost with { Envelope = await h.Keys.SignAsync(lost, now) };
        await c.Handle.SignalAsync(wf => wf.LeaseLostAsync(lost));

        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        h.Scenario.BlockFirstImplementer!.SetResult();
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == "case/AD-2026-004247/implement/a1.r1");
        Assert.Equal(["AD-2026-004247:1", "AD-2026-004247:2"], h.Scenario.Inputs<LeaseRequest>(nameof(FakeActivities.RequestRepoLeaseAsync)).Select(r => r.LeaseId));
    }

    [Fact]
    public async Task Unsigned_pauses_are_dropped()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        StartedCase c = await h.StartCaseAsync("AD-2026-004248");
        await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        PauseCommand unsigned = new("ks-forged", PauseLevel.K2, KillSwitchScope.Global, "forged", await h.NowAsync());
        await c.Handle.SignalAsync(wf => wf.PauseAsync(unsigned));
        // A signed nudge-free round trip: the case keeps waiting at its gate.
        CaseStatus status = await c.Handle.QueryAsync(wf => wf.GetStatus());
        Assert.Equal(CaseStateName.AwaitingApproval, status.State);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.Equal(CaseStateName.AwaitingApproval, (await c.Handle.QueryAsync(wf => wf.GetStatus())).State);
    }

    [Fact]
    public async Task Spend_limit_parks_the_case_and_an_operator_rerun_resumes_it()
    {
        var scenario = new Scenario
        {
            ImplementerFault = run => run == 1 ? new ApplicationFailureException("Spend limit reached", errorType: ErrorTypes.SpendLimit, nonRetryable: true) : null,
        };
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await ApprovedAsync(h, "AD-2026-004249");
        CaseStatus parked = await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.Parked && !s.LeaseHeld, "parked");
        Assert.Equal(ParkReason.SpendLimit, parked.ParkReason);
        Assert.Equal(CaseStateName.Implementing, parked.PriorState);
        await h.WaitForCallsAsync(nameof(FakeActivities.PostOpsNoticeAsync), 1);
        Assert.Contains(h.Scenario.Inputs<OpsNoticeRequest>(nameof(FakeActivities.PostOpsNoticeAsync)), n => n.Kind == OpsNoticeKind.Parked);

        // SpendLimit does not resume by itself (Section 10.7): on-call raises the limit and an operator re-runs the phase.
        string token = await h.CaseTokenAsync(c.Start.WorkflowId, ActorActions.CaseRerun, TestData.Operator, ActorRole.PlatformOnCall);
        RerunPhaseRequest rerun = new(token, PhaseKind.Implement, 1, RerunMode.Retry, "spend_limit_raised");
        await c.Handle.ExecuteUpdateAsync(wf => wf.RerunPhaseAsync(rerun));
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == "case/AD-2026-004249/implement/a1.r1");
    }

    [Fact]
    public async Task LlmUnavailable_parks_and_resumes_in_a_jittered_batch_after_the_breaker_closes()
    {
        int planner = 0;
        var scenario = new Scenario
        {
            BreakerOpen = true,
            StepFault = step => step == "solution-planner" && Interlocked.Increment(ref planner) == 1
                ? new ApplicationFailureException("Breaker open", errorType: ErrorTypes.LlmUnavailable, nonRetryable: true) : null,
        };
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await h.StartCaseAsync("AD-2026-004250");
        CaseStatus parked = await h.WaitForStateAsync(c.Handle, CaseStateName.Parked);
        Assert.Equal(ParkReason.LlmUnavailable, parked.ParkReason);

        // A nudge is only a hint: while the breaker is still open nothing happens.
        await c.Handle.SignalAsync(wf => wf.NudgeAsync(new Nudge(NudgeReason.BreakerClosed, DateTimeOffset.UtcNow)));
        await h.WaitForCallsAsync(nameof(FakeActivities.GetControlStateAsync), 2);
        Assert.Equal(CaseStateName.Parked, (await c.Handle.QueryAsync(wf => wf.GetStatus())).State);

        h.Scenario.BreakerOpen = false;
        await c.Handle.SignalAsync(wf => wf.NudgeAsync(new Nudge(NudgeReason.BreakerClosed, DateTimeOffset.UtcNow)));
        await h.WaitForCallsAsync(nameof(FakeActivities.GetControlStateAsync), 3);
        await h.SkipAsync(CaseLimits.AutoResumeBatch * CaseLimits.AutoResumeBatches);     // the latest jitter slot
        await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == "case/AD-2026-004250/plan/v1.r1");
    }
}
