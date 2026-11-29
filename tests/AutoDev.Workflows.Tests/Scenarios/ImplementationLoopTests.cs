using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Workflows.Tests.Support;

namespace AutoDev.Workflows.Tests.Scenarios;

/// <summary>Scope changes, budget extensions and the implement/verify bound (spec Sections 4.4, 4.5 and 10.10).</summary>
public sealed class ImplementationLoopTests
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
    public async Task A_scope_change_releases_the_lease_and_continues_after_a_delta_approval()
    {
        var scenario = new Scenario();
        scenario.Implementer.Enqueue(AgentRunStatus.ScopeChangeRequested);
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await ApprovedAsync(h, "AD-2026-004260");

        GateView delta = await h.WaitForGateAsync(c.Handle, GateKind.ScopeChange);
        Assert.False((await c.Handle.QueryAsync(wf => wf.GetStatus())).LeaseHeld);
        // The delta is evaluated over the approved scope plus the requested path and rendered as its own digest.
        Assert.Contains(h.Scenario.Inputs<RiskPolicyRequest>(nameof(FakeActivities.EvaluateRiskPolicyAsync)),
            r => r.ApprovedScope?.Contains("src/Timekeeping.Domain/Punches/PunchPairing.cs") == true);
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(delta, TestData.Approver, ApproverRoles, DecisionKind.Approve));

        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        AgentRunInput second = h.Scenario.Inputs<AgentRunInput>(nameof(FakeActivities.RunImplementerAgentAsync))[1];
        Assert.Contains("src/Timekeeping.Domain/Punches/PunchPairing.cs", second.ApprovedScope);
        Assert.Equal(Effort.High, second.Effort);
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == "case/AD-2026-004260/implement/a2");
    }

    [Fact]
    public async Task Projected_spend_over_the_cap_waits_for_a_budget_extension()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { ExploreCostUsd = 17 });
        StartedCase c = await ApprovedAsync(h, "AD-2026-004261");

        GateView budget = await h.WaitForGateAsync(c.Handle, GateKind.BudgetExtension);
        CaseStatus waiting = await c.Handle.QueryAsync(wf => wf.GetStatus());
        Assert.Equal(CaseStateName.AwaitingBudgetApproval, waiting.State);
        Assert.False(waiting.LeaseHeld);
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(budget, TestData.Owner, [ActorRole.CaseOwner], DecisionKind.Approve, newCapUsd: 60));

        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        Assert.Contains(h.Scenario.Inputs<CaseBudgetAdjustment>(nameof(FakeActivities.AdjustCaseBudgetAsync)),
            a => a.NewCapUsd == 60 && a.Reason == BudgetAdjustmentReason.ExtensionApproved);
        Assert.Equal(60m, (await c.Handle.QueryAsync(wf => wf.GetStatus())).CaseCapUsd);
    }

    [Fact]
    public async Task Three_failed_verifications_escalate_and_the_owner_may_grant_two_more_attempts()
    {
        var scenario = new Scenario();
        foreach (bool pass in new[] { false, false, false }) scenario.Verifications.Enqueue(pass);
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await ApprovedAsync(h, "AD-2026-004262");

        GateView escalation = await h.WaitForGateAsync(c.Handle, GateKind.Escalation);
        Assert.False((await c.Handle.QueryAsync(wf => wf.GetStatus())).LeaseHeld);
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.BuildEscalationPackageAsync)));
        Assert.Equal(GateStatus.Decided, await h.DecideAsync(escalation, TestData.Owner, [ActorRole.CaseOwner], DecisionKind.GrantAttempts));

        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        Assert.Equal([Effort.Medium, Effort.High, Effort.XHigh, Effort.XHigh],
            h.Scenario.Inputs<AgentRunInput>(nameof(FakeActivities.RunImplementerAgentAsync)).Select(r => r.Effort));
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == "case/AD-2026-004262/verify/a4");
    }

    [Fact]
    public async Task Cancel_after_the_PR_opened_comments_and_labels_the_PR()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        StartedCase c = await ApprovedAsync(h, "AD-2026-004263");
        await h.WaitForStateAsync(c.Handle, CaseStateName.InReview);
        await h.WaitForNewRunAsync(c);
        string token = await h.CaseTokenAsync(c.Start.WorkflowId, Contracts.Security.ActorActions.CaseCancel, TestData.Requester);
        await c.Handle.ExecuteUpdateAsync(wf => wf.CancelAsync(new CaseCommand(token)));
        Assert.Equal(CaseStateName.Cancelled, (await c.Handle.GetResultAsync<CaseOutcome>()).TerminalState);
        Assert.Contains(h.Scenario.Inputs<PrLabelRequest>(nameof(FakeActivities.AddPrLabelsAsync)), l => l.Labels.Contains(PrLabels.Stopped));
    }
}
