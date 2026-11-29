using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Phases;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace AutoDev.Workflows.Tests.PhaseRuns;

/// <summary>
/// Publish scans the commit with outbound DLP before pushing (spec Section 6.4, review finding HYG-2), and from the commit
/// onward a cancellation no longer stops it: it returns the PR so the case records it before it cancels (Section 10.5, review
/// finding WF-4).
/// </summary>
public sealed class PublishTests
{
    private static async Task<PhaseInput> InputAsync(PhaseHarness h, string caseId, ArtifactRef changeset)
    {
        DateTimeOffset now = await h.Env.GetCurrentTimeAsync();
        var parameters = new PhaseParameters
        {
            Kind = CaseKind.Bug,
            Autonomy = AutonomyLevel.L2,
            Routing = TestData.Routing(),
            PlanVersion = 1,
            PlanSha256 = TestData.Sha("plan-v1"),
            ApprovedTier = RiskTier.Medium,
            ApprovedScope = TestData.Scope,
            ApproverOids = [TestData.Approver],
            RequesterOid = TestData.Requester,
            Lease = PhaseHarness.Lease(now),
        };
        return await h.InputAsync(caseId, PhaseKind.Publish, [changeset, Screens.NewRef(ArtifactTypes.PlanOptions), Screens.NewRef(ArtifactTypes.VerifyReport)],
            parameters);
    }

    [Fact]
    public async Task The_changeset_is_scanned_as_the_commit_before_the_push()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync();
        ArtifactRef changeset = Screens.NewRef(ArtifactTypes.ImplChangeset);
        PhaseInput input = await InputAsync(h, "AD-2026-005201", changeset);
        PrPublication outcome = await h.RunAsync((PublishWorkflow wf) => wf.RunAsync(input), input);

        Assert.Equal(PublishOutcomeKind.Opened, outcome.Kind);
        IReadOnlyList<OutboundScanRequest> scans = h.Scenario.Inputs<OutboundScanRequest>(nameof(FakeActivities.ScanOutboundAsync));
        Assert.Contains(scans, s => s.Target == OutboundTarget.PrBody);
        OutboundScanRequest commit = Assert.Single(scans, s => s.Target == OutboundTarget.Commit);
        Assert.Equal(changeset, commit.ContentRef);
        List<string> order = [.. h.Scenario.Calls.Select(c => c.Activity)];
        Assert.True(order.LastIndexOf(nameof(FakeActivities.ScanOutboundAsync)) < order.IndexOf(nameof(FakeActivities.CreateBranchAndCommitAsync)));
    }

    [Fact]
    public async Task A_commit_the_DLP_blocks_is_never_pushed()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.On<OutboundScanRequest, DlpResult>(ActivityNames.ScanOutbound,
            s => s.Target != OutboundTarget.Commit ? null : Task.FromResult(new DlpResult(DlpVerdict.Blocked, Screens.NewRef(ArtifactTypes.DlpResult), ["MRN"]))));
        PhaseInput input = await InputAsync(h, "AD-2026-005202", Screens.NewRef(ArtifactTypes.ImplChangeset));
        PrPublication outcome = await h.RunAsync((PublishWorkflow wf) => wf.RunAsync(input), input);

        Assert.Equal(PublishOutcomeKind.DlpBlocked, outcome.Kind);
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.CreateBranchAndCommitAsync)));
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.OpenDraftPullRequestAsync)));
    }

    [Fact]
    public async Task A_cancellation_while_reviewers_are_requested_still_returns_the_opened_PR()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.On<ReviewerRequest, ReviewerResult>(ActivityNames.RequestReviewers, async _ =>
        {
            started.TrySetResult();
            await release.Task;
            return new ReviewerResult(true, ReviewerFallback.None);
        }));

        PrPublication outcome = await CancelDuringAsync(h, "AD-2026-005203", started, release);

        Assert.Equal(PublishOutcomeKind.Opened, outcome.Kind);
        Assert.Equal(1488, outcome.Pr?.Number);
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.WriteManifestAsync)));
    }

    [Fact]
    public async Task A_cancellation_during_the_commit_finishes_the_publish_and_returns_the_PR()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.On<CommitRequest, CommitResult>(ActivityNames.CreateBranchAndCommit, async r =>
        {
            started.TrySetResult();
            await release.Task;
            return new CommitResult(r.Branch, "c91f3e7", "tree-1", false);
        }));

        PrPublication outcome = await CancelDuringAsync(h, "AD-2026-005204", started, release);

        Assert.Equal(PublishOutcomeKind.Opened, outcome.Kind);
        Assert.NotNull(outcome.Pr);
        Assert.Equal("c91f3e7", outcome.HeadSha);
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.OpenDraftPullRequestAsync)));
    }

    [Fact]
    public async Task A_cancellation_before_the_commit_still_stops_the_publish()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.On<LlmStepInput, LlmStepResult>(ActivityNames.RunLlmStep, s => s.Step != LlmStepIds.PrNarrator ? null
            : Narrate(started, release)));

        WorkflowFailedException failed = await Assert.ThrowsAsync<WorkflowFailedException>(() => CancelDuringAsync(h, "AD-2026-005205", started, release));

        Assert.IsType<CanceledFailureException>(failed.InnerException);
        Assert.Equal(0, h.Scenario.Count(nameof(FakeActivities.CreateBranchAndCommitAsync)));
    }

    private static async Task<LlmStepResult> Narrate(TaskCompletionSource started, TaskCompletionSource release)
    {
        started.TrySetResult();
        await release.Task;
        return new LlmStepResult(LlmStepStatus.Ok, Screens.NewRef(ArtifactTypes.PrNarrative), [], 0.1m, 0);
    }

    /// <summary>Starts a publish, cancels it once <paramref name="started"/> is set and the run has handled the cancel, then releases the activity.</summary>
    private static async Task<PrPublication> CancelDuringAsync(PhaseHarness h, string caseId, TaskCompletionSource started, TaskCompletionSource release)
    {
        PhaseInput input = await InputAsync(h, caseId, Screens.NewRef(ArtifactTypes.ImplChangeset));
        WorkflowHandle<PublishWorkflow, PrPublication> handle = await h.StartAsync((PublishWorkflow wf) => wf.RunAsync(input), input);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
            await PhaseHarness.CancelAndWaitAsync(handle);
        }
        finally
        {
            release.TrySetResult();
        }
        return await handle.GetResultAsync();
    }
}
