using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Client;

namespace AutoDev.Replay.Tests;

/// <summary>The deterministic runs whose histories are the golden files (S1 plus three other paths).</summary>
public static class GoldenScenarios
{
    private static readonly IReadOnlyList<ActorRole> ApproverRoles = [ActorRole.PlanApprover, ActorRole.TechLead];

    /// <summary>Scenario name, setup and run.</summary>
    public static IReadOnlyList<(string Name, Func<Scenario> Setup, Func<CaseHarness, Task<StartedCase>> Run)> All { get; } =
    [
        ("s1-happy-path", () => Verifying(false), S1Async),
        ("s2-clarification-request-changes", () => new Scenario { ClarifyRounds = 1 }, ClarificationAsync),
        ("s4-escalation-grant-attempts", () => Verifying(false, false, false), EscalationAsync),
        ("s5-pause-scope-change", ScopeChange, PauseAndScopeAsync),
    ];

    private static Scenario Verifying(params bool[] results)
    {
        var scenario = new Scenario();
        foreach (bool pass in results) scenario.Verifications.Enqueue(pass);
        return scenario;
    }

    private static Scenario ScopeChange()
    {
        var scenario = new Scenario();
        scenario.Implementer.Enqueue(AgentRunStatus.ScopeChangeRequested);
        return scenario;
    }

    private static async Task<StartedCase> S1Async(CaseHarness h)
    {
        StartedCase c = await h.StartCaseAsync("AD-2026-004211");
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A");
        await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.InReview && !s.LeaseHeld, "InReview");
        await h.WaitForNewRunAsync(c);
        h.Scenario.PrLifecycle = PrLifecycle.Merged;
        PrEvent merged = await h.PrEventAsync(c.CaseId, PrEventKind.Merged);
        await c.Handle.SignalAsync(wf => wf.PrEventAsync(merged));
        await c.Handle.GetResultAsync<CaseOutcome>();
        return c;
    }

    private static async Task<StartedCase> ClarificationAsync(CaseHarness h)
    {
        StartedCase c = await h.StartCaseAsync("AD-2026-004219");
        await h.WaitForGateAsync(c.Handle, GateKind.Clarification);
        InboundMessage reply = await h.SignedMessageAsync(c.Start, TestData.Inbox("Ev0002", await h.NowAsync()), InboundMessageKind.ThreadReply);
        await c.Handle.ExecuteUpdateAsync(wf => wf.RegisterMessageAsync(reply), new WorkflowUpdateOptions(reply.InboxId));
        GateView v1 = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.DecideAsync(v1, TestData.Approver, ApproverRoles, DecisionKind.RequestChanges, comment: TestData.Inbox("Ev0003", await h.NowAsync()));
        await h.WaitForAsync(c.Handle, s => s.PlanVersion == 2 && s.OpenGateKind == GateKind.PlanApproval, "plan v2");
        string cancel = await h.CaseTokenAsync(c.Start.WorkflowId, ActorActions.CaseCancel, TestData.Requester);
        await c.Handle.ExecuteUpdateAsync(wf => wf.CancelAsync(new CaseCommand(cancel)));
        await c.Handle.GetResultAsync<CaseOutcome>();
        return c;
    }

    private static async Task<StartedCase> EscalationAsync(CaseHarness h)
    {
        StartedCase c = await h.StartCaseAsync("AD-2026-004233");
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A");
        GateView escalation = await h.WaitForGateAsync(c.Handle, GateKind.Escalation);
        await h.DecideAsync(escalation, TestData.Owner, [ActorRole.CaseOwner], DecisionKind.GrantAttempts);
        await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.InReview && !s.LeaseHeld, "InReview");
        await h.WaitForNewRunAsync(c);
        return c;
    }

    private static async Task<StartedCase> PauseAndScopeAsync(CaseHarness h)
    {
        StartedCase c = await h.StartCaseAsync("AD-2026-004246");
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        PauseCommand pause = await h.PauseAsync(c.Handle, PauseLevel.K2);
        await h.WaitForStateAsync(c.Handle, CaseStateName.Paused);
        ResumeRequest resume = await h.ResumeRequestAsync(pause, (TestData.PlatformOwner, ActorRole.AiPlatformOwner), (TestData.Security, ActorRole.SecurityChampion));
        await c.Handle.ExecuteUpdateAsync(wf => wf.ResumeAsync(resume));
        await h.WaitForAsync(c.Handle, s => s.OpenGateKind == GateKind.PlanApproval && s.OpenGateId != gate.GateId, "reopened gate");
        GateView reopened = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.DecideAsync(reopened, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A");
        GateView delta = await h.WaitForGateAsync(c.Handle, GateKind.ScopeChange);
        await h.DecideAsync(delta, TestData.Approver, ApproverRoles, DecisionKind.Approve);
        await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.InReview && !s.LeaseHeld, "InReview");
        await h.WaitForNewRunAsync(c);
        return c;
    }
}
