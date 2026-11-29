using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Client;

namespace AutoDev.Workflows.Tests.Scenarios;

/// <summary>Scenario S1 (spec Section 12.2) end to end on the time-skipping server.</summary>
public sealed class HappyPathTests
{
    [Fact]
    public async Task S1_runs_from_Received_to_InReview_continues_as_new_and_completes_on_merge()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        h.Scenario.Verifications.Enqueue(false);                          // S1-25: attempt 1 fails verification, attempt 2 passes
        StartedCase c = await h.StartCaseAsync("AD-2026-004211");

        // Update-with-start ran RegisterMessage before RunAsync; a redelivery attaches to the same case and update.
        Assert.Equal(new CaseAck("AD-2026-004211", CaseStateName.Received), c.Ack);
        Assert.Equal(c.Ack, await h.RegisterWithStartAsync(c.Start, c.First));

        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        Assert.Equal(1, gate.PlanVersion);
        // A Reject click resubmitted as Approve: the token's dec claim says Reject, so the validator refuses it (Section 8.5).
        await Assert.ThrowsAnyAsync<Exception>(() => h.DecideAsync(gate, TestData.Approver, [ActorRole.PlanApprover, ActorRole.TechLead],
            DecisionKind.Approve, "A", tokenDecision: DecisionKind.Reject, updateId: "swapped-click"));
        Assert.Equal(GateStatus.Approved, await h.DecideAsync(gate, TestData.Approver, [ActorRole.PlanApprover, ActorRole.TechLead], DecisionKind.Approve, "A"));

        // InReview releases the lease (keeping a soft claim) before the quiescent boundary.
        CaseStatus review = await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.InReview && !s.LeaseHeld, "InReview without a lease");
        Assert.Equal(1488, review.Pr?.Number);
        // Continue-as-new at the quiescent InReview boundary: a new run carries the snapshot.
        await h.WaitForNewRunAsync(c);
        CaseStatus afterRollover = await c.Handle.QueryAsync(wf => wf.GetStatus());
        Assert.Equal(CaseStateName.InReview, afterRollover.State);
        Assert.Equal(1, afterRollover.PlanVersion);

        h.Scenario.PrLifecycle = PrLifecycle.Merged;
        PrEvent merged = await h.PrEventAsync(c.CaseId, PrEventKind.Merged);
        await c.Handle.SignalAsync(wf => wf.PrEventAsync(merged));
        CaseOutcome outcome = await c.Handle.GetResultAsync<CaseOutcome>();

        Assert.Equal(CaseStateName.Completed, outcome.TerminalState);
        Assert.Equal(
            [
                CaseStateName.Triaging, CaseStateName.Investigating, CaseStateName.Planning, CaseStateName.AwaitingApproval,
                CaseStateName.AwaitingRepoLease, CaseStateName.Implementing, CaseStateName.Verifying, CaseStateName.Implementing,
                CaseStateName.Verifying, CaseStateName.Publishing, CaseStateName.InReview, CaseStateName.Completed,
            ],
            h.Scenario.States());
        // Effort steps up after the verification failure (Section 4.5), with the verify report as feedback.
        IReadOnlyList<AgentRunInput> runs = h.Scenario.Inputs<AgentRunInput>(nameof(FakeActivities.RunImplementerAgentAsync));
        Assert.Equal([Effort.Medium, Effort.High], runs.Select(r => r.Effort));
        Assert.Contains(runs[1].Feedback, f => f.Type == Contracts.Artifacts.ArtifactTypes.VerifyReport);
        Assert.Contains(h.Scenario.Inputs<JiraTransitionRequest>(nameof(FakeActivities.TransitionJiraIssueAsync)), t => t.Target == JiraTarget.Done);
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.OpenDraftPullRequestAsync)));
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == WorkflowIds.Learning(c.CaseId));
        Assert.Contains(h.Scenario.WorkflowIds.Keys, id => id == "case/AD-2026-004211/implement/a2");
        AssertPhaseValues(h, gate);
        // Every payload in every history of the case stays under 256 KB (Section 4.2).
        Assert.InRange(await HistoryPayloads.LargestAsync(h, c), 1, Contracts.Temporal.PayloadGuard.MaxBytes);
    }

    /// <summary>What S1's phases pass each other as values (phase-3 contract changes C2, C3, C9, C13 and C14).</summary>
    private static void AssertPhaseValues(CaseHarness h, GateView gate)
    {
        const string intake = "case/AD-2026-004211/intake/a1";
        Assert.All(h.Scenario.Inputs<LlmStepInput>(nameof(FakeActivities.RunLlmStepAsync)), s => Assert.Equal(Phases.LlmStepVersions.Pinned, s.StepVersion));
        // Intake stores and routes the first message itself, from the inbox refs in its parameters (rows 5 to 9).
        Assert.Contains(h.Scenario.Calls, call => call.WorkflowId == intake && call.Input is StoreRawMessageRequest { Inbox.InboxId: "slack:T024BE7LD:Ev0001" });
        Assert.Contains(h.Scenario.Calls, call => call.WorkflowId == intake && call.Activity == nameof(FakeActivities.EvaluateRoutingPolicyAsync));
        Assert.DoesNotContain(h.Scenario.Calls, call => call.WorkflowId == "case/AD-2026-004211" && call.Activity == nameof(FakeActivities.StoreRawMessageAsync));

        // The Implementer's pod is bound to the approved scope plus tests; ConfirmRepro filters on the Reproducer's tests.
        SandboxRequest writable = h.Scenario.Inputs<SandboxRequest>(nameof(FakeActivities.AcquireSandboxAsync)).First(r => r.Mode == SandboxMode.Writable);
        Assert.Equal(Phases.ImplementationWorkflow.WritableScope(new() { ApprovedScope = TestData.Scope }), writable.WritableScope);
        Assert.All(h.Scenario.Inputs<SandboxRequest>(nameof(FakeActivities.AcquireSandboxAsync)).Where(r => r.Mode != SandboxMode.Writable),
            r => Assert.Empty(r.WritableScope));
        ReproConfirmRequest confirm = Assert.Single(h.Scenario.Inputs<ReproConfirmRequest>(nameof(FakeActivities.ConfirmReproAsync)));
        Assert.Equal(["Timekeeping.Tests.ShiftWindowTests.Overnight_shift_spans_midnight"], confirm.ReproTestNames);

        // Changeset risk is evaluated against the approved plan.options (contractChanges).
        Assert.All(h.Scenario.Inputs<RiskPolicyRequest>(nameof(FakeActivities.EvaluateRiskPolicyAsync)).Where(r => r.Subject == RiskSubject.Changeset),
            r => Assert.Equal(Contracts.Artifacts.ArtifactTypes.PlanOptions, r.ApprovedOptionRef?.Type));

        // The provenance block is rendered by code from the approved digest and approvers, and goes into the PR.
        ProvenanceRequest provenance = Assert.Single(h.Scenario.Inputs<ProvenanceRequest>(nameof(FakeActivities.RenderProvenanceAsync)));
        Assert.Equal((1, gate.PlanSha256), (provenance.PlanVersion, provenance.PlanSha256));
        Assert.Equal([TestData.Approver], provenance.ApproverOids);
        Assert.Contains(provenance.Producers!, p => p.Type == Contracts.Artifacts.ArtifactTypes.PrNarrative);
        Assert.Equal("policy@2026.11.1", provenance.PolicyVersion);
        OpenPrRequest open = Assert.Single(h.Scenario.Inputs<OpenPrRequest>(nameof(FakeActivities.OpenDraftPullRequestAsync)));
        Assert.Equal(Contracts.Artifacts.ArtifactTypes.PrProvenance, open.ProvenanceRef.Type);

        // Jira "on request of" is the requester's OID, rendered by the activity; never text.
        Assert.Equal(TestData.Requester, Assert.Single(h.Scenario.Inputs<JiraIssueRequest>(nameof(FakeActivities.CreateOrLinkJiraIssueAsync))).RequesterOid);
        Assert.All(h.Scenario.Inputs<JiraCommentRequest>(nameof(FakeActivities.CommentJiraIssueAsync)), r => Assert.Equal(TestData.Requester, r.RequesterOid));
    }
}
