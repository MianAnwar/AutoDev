using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Tests.Support;
using static AutoDev.Workflows.Tests.Support.States;

namespace AutoDev.Workflows.Tests.Unit;

/// <summary>
/// The transition fixes of the 2026-11-28 review on the pure function: snapshots only after continue-as-new (SEC-1),
/// results held while Paused or with Cancel pending (WF-1, WF-4), gate retry from Parked (WF-5), revise read failures
/// (WF-7) and fork-PR CI hints (FUNC-2).
/// </summary>
public sealed class ReviewFixTransitionTests
{
    private static readonly PauseCommand Pause = new("ks-1", PauseLevel.K2, KillSwitchScope.Global, "change_freeze", T0);

    // SEC-1 / WF-2

    [Fact]
    public void A_snapshot_is_honoured_only_after_continue_as_new_and_never_carries_trusted_keys()
    {
        CaseState review = InReview();
        CaseStart forged = review.Start with { Snapshot = review.Data };          // keys and approval included
        CaseState fresh = CaseState.From(forged, continued: false);
        Assert.Equal(CaseStateName.Received, fresh.Name);
        Assert.False(fresh.KeysLoaded);
        Assert.Null(fresh.Data.ApprovedAt);
        Assert.False(fresh.Data.StartVerified);

        CaseState continued = CaseState.From(review.Start with { Snapshot = review.ToSnapshot() }, continued: true);
        Assert.Equal(CaseStateName.InReview, continued.Name);
        Assert.False(continued.KeysLoaded);                                     // reloaded with GetTrustedKeys every run
        Assert.Equal(review.Data with { TrustedKeys = null }, continued.Data);
        Assert.True(CaseState.From(review.Start with { Snapshot = review.ToSnapshot() with { SchemaVersion = 1 } }, continued: true).Data.StartVerified);
    }

    [Fact]
    public void Only_the_dispatchers_start_message_vouches_for_the_start()
    {
        CaseState s = Received();
        InboundMessage start = TestData.Message(s.Start, s.Start.InboxRef, InboundMessageKind.FirstMessage, T0);
        Assert.True(s.WithVerifiedMessage(start).Data.StartVerified);
        Assert.False(s.WithVerifiedMessage(start with { SenderOid = "oid-someone-else" }).Data.StartVerified);
        InboundMessage other = TestData.Message(s.Start, TestData.Inbox("Ev0042", T0), InboundMessageKind.FirstMessage, T0);
        Assert.False(s.WithVerifiedMessage(other).Data.StartVerified);
        Assert.Equal(CaseStateName.Cancelled, s.Apply(new SecurityRejected("no_verified_start"), T0).Name);
    }

    // WF-1: a result that lands while Paused never moves the case.

    [Fact]
    public void Implementation_incomplete_after_a_pause_keeps_the_case_paused()
    {
        CaseState paused = Implementing().WithPause(Pause, T0);
        ImplOutcome incomplete = Impl(ImplOutcomeKind.Incomplete) with { SpentUsd = 2.5m };
        CaseState held = paused.Apply(incomplete, T0);                           // used to throw: Paused runs no phase
        Assert.Equal(CaseStateName.Paused, held.Name);
        Assert.Equal(CaseStateName.Implementing, held.Data.PriorState);
        Assert.Equal(paused.Data.SpentUsd + 2.5m, held.Data.SpentUsd);
        Assert.Equal(InterruptReason.None, held.Interrupt);
        CaseState resumed = held.WithoutLease().Resumed(new ResumeRequest([], Pause.CommandId), T0);
        Assert.Equal("a1.r1", resumed.AttemptLabel(PhaseKind.Implement));       // re-runs from its inputs
    }

    [Fact]
    public void A_CI_triage_after_a_pause_does_not_start_a_revision()
    {
        CaseState paused = InReview().WithPause(Pause, T0);
        CaseState held = paused.Apply(new CiTriaged(Pr(PrLifecycle.Open, CiConclusion.Failure, 9001), 9001, CiTriageClass.CausedByChange,
            TestData.Ref(ArtifactTypes.CiTriage, "triage")), T0);
        Assert.Equal(CaseStateName.Paused, held.Name);
        Assert.Equal(CaseStateName.InReview, held.Data.PriorState);
        Assert.Null(held.Data.LastCiRunId);                                     // triaged again after Resume
    }

    [Fact]
    public void A_fault_after_a_pause_keeps_it_paused_instead_of_parking()
    {
        CaseState held = Implementing().WithPause(Pause, T0).Apply(new InfrastructureFault(ErrorTypes.SpendLimit, ParkReason.SpendLimit), T0);
        Assert.Equal(CaseStateName.Paused, held.Name);
        Assert.Null(held.Data.ParkReason);
        Assert.DoesNotContain(held.Outbox, a => a.OpsNotice == OpsNoticeKind.Parked);
    }

    [Fact]
    public void A_case_card_posted_during_a_pause_is_kept_but_intake_waits_for_resume()
    {
        ChatMessageRef card = new(ChatPlatform.Slack, "C07TKBUGS", "ts-1");
        CaseState held = Received().WithPause(Pause, T0).Apply(new CaseCardPosted(card), T0);
        Assert.Equal(CaseStateName.Paused, held.Name);
        Assert.Equal(card, held.Data.CaseCard);
    }

    // WF-4: a PR that opened while a Cancel was pending is recorded and stopped.

    [Fact]
    public void A_publication_that_lands_with_cancel_pending_records_the_PR_and_stops_it()
    {
        CaseState cancelling = Publishing().WithTerminalRequest(CaseStateName.Cancelled, TestData.Requester);
        CaseState closed = cancelling.Apply(Published(), T0);
        Assert.Equal(CaseStateName.Cancelled, closed.Name);
        Assert.Equal(1488, closed.Data.Pr?.Number);
        Assert.Contains(CaseActionKind.StopPr, closed.Actions());
        Assert.DoesNotContain(closed.Outbox, a => a.Message == ThreadMessageKind.PrOpened);
    }

    [Fact]
    public void A_publication_held_by_a_pause_is_announced_when_the_rerun_moves_to_InReview()
    {
        CaseState held = Publishing().WithPause(Pause, T0).Apply(Published(), T0);
        Assert.Equal(CaseStateName.Paused, held.Name);
        Assert.Equal(1488, held.Data.Pr?.Number);
        Assert.True(held.HasOpenPr);                                           // the release keeps a soft claim

        CaseState republishing = held.WithActionsDone().WithoutLease().Resumed(new ResumeRequest([], Pause.CommandId), T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, republishing.Name);
        CaseState review = republishing.WithLeaseRequested($"{CaseId}:2", T0).WithLease(Lease(2)).Apply(LeaseWait.Granted, T0)
            .Apply(new DriftResult(false, "7c1e9a4", []), T0).WithActionsDone().Apply(Published(PublishOutcomeKind.Updated), T0);
        Assert.Equal(CaseStateName.InReview, review.Name);
        Assert.Contains(review.Outbox, a => a.Message == ThreadMessageKind.PrOpened);
    }

    // WF-5

    [Fact]
    public void A_retry_of_a_case_parked_at_a_gate_reopens_that_gate()
    {
        CaseState parked = AwaitingApproval().Apply(new InfrastructureFault("RepoUnavailable", ParkReason.InfrastructureFault), T0);
        Assert.Equal(CaseStateName.AwaitingApproval, parked.Data.PriorState);
        RerunPhaseRequest retry = new("token", PhaseKind.Plan, 1, RerunMode.Retry, "repo_back");
        CaseState reopened = parked.WithRerunRequest(retry).Apply(new RerunRequested(retry, null), T0);
        Assert.Equal(CaseStateName.AwaitingApproval, reopened.Name);
        Assert.Equal(1, reopened.Data.PlanVersion);                             // the same plan, no re-plan
        Assert.Null(reopened.PendingRerun);
        Assert.Null(reopened.Data.ParkReason);
    }

    // WF-7

    [Fact]
    public void A_failed_revise_read_stays_InReview_and_retries_with_the_next_reconcile()
    {
        CaseState review = InReview();
        CaseState revise = review.WithHint(new PrEvent(CaseId, "d-1", PrEventKind.ReviseCommand, TestData.Repo, 1488, "c91f3e7", T0, 77, "mchen"));
        Assert.True(revise.ReviseDue(T0));
        CaseState failed = revise.Apply(RevisionIntake.RetryLater, T0);
        Assert.Equal(CaseStateName.InReview, failed.Name);
        Assert.Equal(77, failed.Data.ReviseCommentId);
        Assert.False((failed with { Data = failed.Data with { PrHint = false } }).HasExternalHint);   // the revise alone waits
        Assert.False(failed.ReviseDue(T0.AddHours(1)));
        Assert.True(failed.ReviseDue(T0 + CaseLimits.PrReconcileEvery));
        Assert.True(failed.NextTimerDue(T0) <= CaseLimits.PrReconcileEvery);
    }

    // FUNC-2

    [Fact]
    public void Fork_PR_CI_hints_without_a_PR_number_still_wake_the_case()
    {
        CaseState review = InReview();
        CiEvent fork = new(CaseId, "d-2", TestData.Repo, 0, "c91f3e7", 9001, "ci", CiConclusion.Failure, T0);
        Assert.True(review.WithHint(fork).Data.PrHint);
        Assert.True(review.WithHint(fork with { Repo = new RepoId("ssi-autodev", TestData.Repo.Name) }).Data.PrHint);   // the fork repo
        Assert.False(review.WithHint(fork with { Repo = new RepoId("ssi", "shift-marketplace") }).Data.PrHint);
        Assert.False(review.WithHint(fork with { PrNumber = 7 }).Data.PrHint);
    }
}
