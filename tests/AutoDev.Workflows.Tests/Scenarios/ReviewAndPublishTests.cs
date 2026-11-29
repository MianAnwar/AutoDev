using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Tests.Support;

namespace AutoDev.Workflows.Tests.Scenarios;

/// <summary>
/// InReview work and publishing details (spec Sections 2.3 rows 29 to 31, 4.4, 5.4 and 8.6): the CI summary before
/// <c>ci-triage</c>, the revise threads' file paths, the fork owner from policy, and a re-acquired Implementer sandbox.
/// </summary>
public sealed class ReviewAndPublishTests
{
    private static readonly IReadOnlyList<ActorRole> ApproverRoles = [ActorRole.PlanApprover, ActorRole.TechLead];

    private static async Task<StartedCase> InReviewAsync(CaseHarness h, string caseId)
    {
        StartedCase c = await h.StartCaseAsync(caseId);
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A");
        await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.InReview && !s.LeaseHeld, "InReview");
        await h.WaitForNewRunAsync(c);
        return c;
    }

    [Fact]
    public async Task A_failed_CI_run_is_summarized_before_triage_and_a_change_caused_failure_revises_with_the_summary()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { CiClass = "caused_by_change" });
        StartedCase c = await InReviewAsync(h, "AD-2026-004270");

        h.Scenario.Ci = CiConclusion.Failure;
        h.Scenario.CiRunId = 9001;
        PrEvent pushed = await h.PrEventAsync(c.CaseId, PrEventKind.Synchronized);
        await c.Handle.SignalAsync(wf => wf.PrEventAsync(pushed));
        await h.WaitForCallsAsync(nameof(FakeActivities.UpdatePullRequestAsync), 1);

        // Row 30: the run's logs become ci.summary, pinned to the head AutoDev pushed, and ci-triage reads it.
        CiSummaryRequest summary = Assert.Single(h.Scenario.Inputs<CiSummaryRequest>(nameof(FakeActivities.BuildCiSummaryAsync)));
        Assert.Equal(9001, summary.RunId);
        Assert.Equal("c91f3e7", summary.HeadSha);
        LlmStepInput triage = Assert.Single(h.Scenario.Inputs<LlmStepInput>(nameof(FakeActivities.RunLlmStepAsync)), s => s.Step == LlmStepIds.CiTriage);
        Assert.Contains(triage.Inputs, a => a.Type == ArtifactTypes.CiSummary);
        // Caused by the change: the repair gets the triage and the summary as feedback.
        AgentRunInput repair = h.Scenario.Inputs<AgentRunInput>(nameof(FakeActivities.RunImplementerAgentAsync))[^1];
        Assert.Contains(repair.Feedback, f => f.Type == ArtifactTypes.CiSummary);
        Assert.Contains(repair.Feedback, f => f.Type == ArtifactTypes.CiTriage);
    }

    [Fact]
    public async Task A_revise_command_passes_the_threads_file_paths_to_the_revision_request()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        StartedCase c = await InReviewAsync(h, "AD-2026-004271");

        PrEvent revise = await h.PrEventAsync(c.CaseId, PrEventKind.ReviseCommand, commentId: 77);
        await c.Handle.SignalAsync(wf => wf.PrEventAsync(revise));
        await h.WaitForCallsAsync(nameof(FakeActivities.UpdatePullRequestAsync), 1);

        // Row 31: the paths every thread comments on, distinct and ordered, checked against the approved scope.
        RevisionBuildRequest build = Assert.Single(h.Scenario.Inputs<RevisionBuildRequest>(nameof(FakeActivities.BuildRevisionRequestAsync)));
        Assert.Equal([TestData.Scope[0], TestData.Scope[1]], build.RequestedPaths);
        Assert.Equal(TestData.Scope, build.ApprovedScope);
        // Only the screened texts reach the Implementer, never the redacted threads (findings HYG-3 and HYG-4).
        Assert.Equal(2, build.CommentRefs.Count);
        Assert.All(build.CommentRefs, r => Assert.Equal(ArtifactTypes.IntakeScreened, r.Type));
    }

    [Fact]
    public async Task A_revise_thread_the_screen_withholds_rejects_the_revision_and_the_case_stays_InReview()
    {
        bool armed = false;
        var scenario = new Scenario
        {
            StepFault = step => armed && step == LlmStepIds.ContentSafetyScreen
                ? new Temporalio.Exceptions.ApplicationFailureException("injected", errorType: ErrorTypes.SchemaInvalid, nonRetryable: true)
                : null,
        };
        await using CaseHarness h = await CaseHarness.StartAsync(scenario);
        StartedCase c = await InReviewAsync(h, "AD-2026-004275");

        armed = true;
        PrEvent revise = await h.PrEventAsync(c.CaseId, PrEventKind.ReviseCommand, commentId: 78);
        await c.Handle.SignalAsync(wf => wf.PrEventAsync(revise));
        await h.WaitForCallsAsync(nameof(FakeActivities.CollectReviewCommentsAsync), 1);
        await Task.Delay(TimeSpan.FromMilliseconds(1500), TestContext.Current.CancellationToken);

        // The screen could not judge the thread: nothing of it reaches a model, and no revision round starts.
        Assert.Equal(CaseStateName.InReview, (await c.Handle.QueryAsync(wf => wf.GetStatus())).State);
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.BuildRevisionRequestAsync)));
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.RunImplementerAgentAsync)));
        // A rejection, not a read failure: the comment is not read again with the next reconcile.
        await h.SkipAsync(CaseLimits.PrReconcileEvery + TimeSpan.FromMinutes(30));
        await Task.Delay(TimeSpan.FromMilliseconds(1500), TestContext.Current.CancellationToken);
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.CollectReviewCommentsAsync)));
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.BuildRevisionRequestAsync)));
    }

    [Fact]
    public async Task The_PR_is_published_from_the_fork_the_routing_policy_names()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        await InReviewAsync(h, "AD-2026-004272");
        CommitRequest commit = Assert.Single(h.Scenario.Inputs<CommitRequest>(nameof(FakeActivities.CreateBranchAndCommitAsync)));
        OpenPrRequest open = Assert.Single(h.Scenario.Inputs<OpenPrRequest>(nameof(FakeActivities.OpenDraftPullRequestAsync)));
        Assert.Equal(TestData.ForkOwner, commit.ForkOwner);
        Assert.Equal(TestData.ForkOwner, open.HeadOwner);
    }

    [Fact]
    public async Task Without_a_fork_owner_publish_parks_instead_of_guessing_one()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { ForkOwner = null });
        StartedCase c = await h.StartCaseAsync("AD-2026-004273");
        GateView gate = await h.WaitForGateAsync(c.Handle, GateKind.PlanApproval);
        await h.DecideAsync(gate, TestData.Approver, ApproverRoles, DecisionKind.Approve, "A");

        CaseStatus parked = await h.WaitForAsync(c.Handle, s => s.State == CaseStateName.Parked && !s.LeaseHeld, "parked");
        Assert.Equal(CaseStateName.Publishing, parked.PriorState);
        Assert.Equal(ParkReason.InfrastructureFault, parked.ParkReason);
        // Checked before any spend or write: no narrator call, no commit.
        Assert.DoesNotContain(h.Scenario.Inputs<LlmStepInput>(nameof(FakeActivities.RunLlmStepAsync)), s => s.Step == LlmStepIds.PrNarrator);
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.CreateBranchAndCommitAsync)));
    }

    [Fact]
    public async Task The_changeset_comes_from_the_sandbox_a_retried_attempt_reacquired()
    {
        await using CaseHarness h = await CaseHarness.StartAsync(new Scenario { ReacquireImplementerSandbox = true });
        await InReviewAsync(h, "AD-2026-004274");

        AgentRunInput run = Assert.Single(h.Scenario.Inputs<AgentRunInput>(nameof(FakeActivities.RunImplementerAgentAsync)));
        ChangesetExtractionRequest extract = Assert.Single(h.Scenario.Inputs<ChangesetExtractionRequest>(nameof(FakeActivities.ExtractChangesetAsync)));
        Assert.Equal($"{run.Sandbox.SandboxId}-a2", extract.Sandbox.SandboxId);
        Assert.Equal(2, extract.Sandbox.Attempt);
        Assert.Contains(h.Scenario.Inputs<SandboxReleaseRequest>(nameof(FakeActivities.ReleaseSandboxAsync)), r => r.SandboxId == extract.Sandbox.SandboxId);
    }
}
