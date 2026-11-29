using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Coordination;
using AutoDev.Contracts.Model;
using AutoDev.Workflows.Phases;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Cases;

public sealed partial class CaseWorkflow
{
    /// <summary>AwaitingRepoLease: request a lease once (signal-with-start to the coordinator), then wait for the grant or 24 h.</summary>
    private async Task<object> WaitForLeaseAsync()
    {
        if (_s.Lease is null && _s.Data.LeaseRequestedId is null)
        {
            LeaseRequest request = _s.LeaseRequest(Workflow.UtcNow);       // lease ID {caseId}:{n}, scope paths
            // Recorded before the request: the coordinator can grant before the activity returns, and that grant must be
            // accepted. If the request fails, the park releases the pending ID (finding WF-3).
            _s = _s.WithLeaseRequested(request.LeaseId, Workflow.UtcNow);
            Workflow.Logger.LeaseRequested(request.LeaseId);
            await Workflow.ExecuteActivityAsync((IRepoActivities a) => a.RequestRepoLeaseAsync(request), ActivityOptionsCatalog.LeaseRequest);
        }
        if (_s.Lease is null)
        {
            await Workflow.WaitConditionAsync(() => _s.Lease is not null || _s.OnHold || _s.InterruptRequested || _s.Data.PendingNudge is not null,
                _s.NextTimerDue(Workflow.UtcNow));
        }
        if (_s.OnHold || _s.InterruptRequested) return new PhaseInterrupted(_s.Interrupt);
        return _s.Lease is not null ? LeaseWait.Granted : LeaseWait.TimerDue;
    }

    /// <summary>
    /// InReview: wait for a webhook hint or the next timer (PR reconcile every 6 h, nudges at 2 and 7 business days, the CI
    /// re-run follow-up and the stale notice at 30 days). Webhooks are hints: the PR is re-read with <c>FetchPrState</c>.
    /// </summary>
    private async Task<object> WaitForReviewAsync()
    {
        bool woke = _s.HasExternalHint || await Workflow.WaitConditionAsync(
            () => _s.HasExternalHint || _s.OnHold || _s.InterruptRequested || _s.Data.PendingNudge is not null, _s.NextTimerDue(Workflow.UtcNow));
        if (_s.OnHold || _s.InterruptRequested) return new PhaseInterrupted(_s.Interrupt);
        if (_s.ReviseDue(Workflow.UtcNow) && _s.Data.ReviseCommentId is { } commentId) return await ReadRevisionAsync(commentId);
        if (!woke && _s.Data.PendingNudge is null) return await ReconcileAsync(new ReviewTimerDue(Workflow.UtcNow));
        return await ReconcileAsync(null);
    }

    /// <summary>Re-reads the PR (ETag) and triages a new CI failure; a failed read keeps the case InReview (Section 10.6).</summary>
    private async Task<object> ReconcileAsync(ReviewTimerDue? timer)
    {
        PrState state;
        try
        {
            state = await FetchPrStateAsync();
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            return (object?)timer ?? PrReadFailed.Instance;                // the next reconcile retries
        }
        if (_s.NeedsCiTriage(state)) return await TriageCiAsync(state);
        if (state.State != PrLifecycle.Open || timer is null) return state;
        _s = _s.Apply(state, Workflow.UtcNow);                              // keep the activity time current, then run the timers
        return timer;
    }

    private Task<PrState> FetchPrStateAsync()
    {
        PrRef pr = _s.Data.Pr ?? throw new InvalidOperationException("InReview without a PR");
        return Workflow.ExecuteActivityAsync((IGitHubActivities a) => a.FetchPrStateAsync(pr), Cancellable(ActivityOptionsCatalog.GitHub));
    }

    /// <summary>Classifies a failed CI run with <c>ci-triage</c> (Section 4.4 InReview rows).</summary>
    private async Task<CiTriaged> TriageCiAsync(PrState state)
    {
        long runId = state.LatestCiRunId ?? 0;
        ArtifactScope scope = _s.ReviewScope();
        try
        {
            // ci.summary from the run's logs, read again by run ID and pinned to the head AutoDev pushed (row 30).
            CiSummaryRequest summaryRequest = new(scope, state.Pr, runId, _s.Data.PrHeadSha ?? state.HeadSha);
            CiSummaryResult summary = await Workflow.ExecuteActivityAsync((IWorkContextActivities a) => a.BuildCiSummaryAsync(summaryRequest),
                Cancellable(ActivityOptionsCatalog.Redaction));
            IReadOnlyList<ArtifactRef> inputs = [.. new[] { ArtifactTypes.ImplChangeset, ArtifactTypes.VerifyReport }
                .Select(t => _s.Data.LatestArtifacts.TryGetValue(t, out ArtifactRef? a) ? a : null).Append(summary.SummaryRef).OfType<ArtifactRef>()];
            LlmStepInput step = new(scope, PhaseKind.Publish, _s.Attempt(PhaseKind.Publish), LlmStepIds.CiTriage, LlmStepVersions.Pinned,
                IdempotencyKeys.InputSha256(inputs), inputs, _s.Data.ConfigSnapshot!);
            LlmStepResult triage = await Workflow.ExecuteActivityAsync((ILlmStepActivities a) => a.RunLlmStepAsync(step), Cancellable(ActivityOptionsCatalog.LlmStep));
            ArtifactRef? triageRef = PhaseRun.Output(triage, ArtifactTypes.CiTriage);
            CiTriageClass ciClass = CiTriageClass.Flaky;
            if (triageRef is not null)
            {
                ArtifactFactsRequest factsRequest = new(triageRef);
                ArtifactFacts facts = await Workflow.ExecuteActivityAsync((IArtifactFactsActivities a) => a.ReadArtifactFactsAsync(factsRequest),
                    Cancellable(ActivityOptionsCatalog.ArtifactIo));
                ciClass = facts.Get(FactKeys.CiClass) switch
                {
                    "caused_by_change" => CiTriageClass.CausedByChange,
                    "infrastructure" => CiTriageClass.Infrastructure,
                    "pre_existing" => CiTriageClass.PreExisting,
                    _ => CiTriageClass.Flaky,
                };
            }
            return new CiTriaged(state, runId, ciClass, triageRef, summary.SummaryRef);
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            // Triage is advice: without it the conservative path asks a human to re-run once.
            return new CiTriaged(state, runId, CiTriageClass.Flaky, null);
        }
    }

    /// <summary>
    /// A <c>/autodev revise</c> comment (Section 4.4): re-read the PR and the comment by ID, screen each unresolved thread
    /// of that reviewer, and build <c>revision.request</c> within the approved scope.
    /// </summary>
    private async Task<RevisionIntake> ReadRevisionAsync(long commentId)
    {
        if (!_s.CanRevise) return new RevisionIntake(true, null, null, [], null);   // the transition notifies the owner
        try
        {
            return await CollectRevisionAsync(commentId);
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            // Reading the PR or the comment failed after its retries: stay InReview and retry with the next reconcile, as
            // ReconcileAsync does; FetchPrState never parks (Section 10.6, finding WF-7).
            Workflow.Logger.NotificationDebt("ReadRevision", FailureClassifierType(e));
            return RevisionIntake.RetryLater;
        }
    }

    private async Task<RevisionIntake> CollectRevisionAsync(long commentId)
    {
        PrState pr = await FetchPrStateAsync();
        ArtifactScope scope = _s.ReviewScope();
        ReviewCommentsRequest collect = new(scope, pr.Pr, commentId, _s.Data.ReviseRequestedBy ?? "", _s.Data.PrHeadSha ?? pr.HeadSha,
            _s.Data.LastPrActivityAt ?? _s.Data.PrOpenedAt ?? Workflow.UtcNow);
        ReviewComments comments = await Workflow.ExecuteActivityAsync((IWorkContextActivities a) => a.CollectReviewCommentsAsync(collect),
            Cancellable(ActivityOptionsCatalog.Redaction));
        if (!comments.Accepted) return new RevisionIntake(false, comments.RejectionReason, null, [], pr);

        var commentRefs = new List<ArtifactRef>();
        var quarantined = new List<ArtifactRef>();
        int round = _s.Data.Counters.RevisionRounds + 1;
        foreach (RedactionResult thread in comments.Threads)
        {
            IReadOnlyList<ArtifactRef> screenInputs = [thread.RedactedRef];
            LlmStepInput screen = new(scope, PhaseKind.Implement, round, LlmStepIds.ContentSafetyScreen, LlmStepVersions.Pinned,
                IdempotencyKeys.InputSha256(screenInputs), screenInputs, _s.Data.ConfigSnapshot!);
            LlmStepResult? screened;
            try
            {
                screened = await Workflow.ExecuteActivityAsync((ILlmStepActivities a) => a.RunLlmStepAsync(screen), Cancellable(ActivityOptionsCatalog.LlmStep));
            }
            catch (ActivityFailureException e) when (ContentScreen.IsContentFailure(e))
            {
                screened = null;
            }
            // Fail closed (findings HYG-3 and HYG-4): only the screened text reaches the Implementer, and a thread the screen
            // withheld (refused, failed or no screened text) rejects the whole revision.
            ScreenVerdict verdict = ContentScreen.Assess(screened, screenInputs, thread.InjectionSuspected);
            if (verdict.Reason is { } reason) Workflow.Logger.ScreenFailedClosed(_s.CaseId, reason, verdict.Withheld);
            if (verdict.Withheld) return new RevisionIntake(false, IntakeWorkflow.ScreenWithheldReason, null, [], pr);
            commentRefs.AddRange(verdict.Screened);
            if (verdict.QuarantineRef is { } quarantine) quarantined.Add(quarantine);
        }
        // The threads' file paths must lie within the approved scope (row 31); BuildRevisionRequest rejects anything else.
        RevisionBuildRequest build = new(scope, round, comments.RequestedByOid ?? "", comments.CommentBodySha256 ?? "", commentRefs, quarantined,
            comments.RequestedPaths(), _s.Data.ScopePaths);
        RevisionRequestResult built = await Workflow.ExecuteActivityAsync((IWorkContextActivities a) => a.BuildRevisionRequestAsync(build),
            Cancellable(ActivityOptionsCatalog.ArtifactIo));
        return new RevisionIntake(built.Accepted, built.RejectionReason, built.RevisionRef, built.ScopePaths, pr);
    }

    /// <summary>
    /// The Paused and Parked overlays: wait for Resume, RerunPhase, Cancel, or a nudge. Parked cases escalate to ops after
    /// 1 business day and resume automatically in a jittered batch when the breaker closes or the budget resets.
    /// </summary>
    private async Task HoldAsync()
    {
        // A re-run accepted before a Pause waits for the Resume: nothing moves a Paused case forward (finding WF-1).
        while (_s.OnHold && !_s.InterruptRequested && (_s.PendingRerun is null || _s.Paused) && _s.TerminalRequest is null)
        {
            DateTimeOffset now = Workflow.UtcNow;
            if (_s.AutoResumeDue(now))
            {
                _s = _s.AutoResumed(now);
                return;
            }
            if (_s.Data.PendingNudge is { } nudge)
            {
                await HandleHoldNudgeAsync(nudge);
                continue;
            }
            if (_s.ParkedOverdueAt() is { } overdue && overdue <= now)
            {
                _s = _s.WithParkedOverdue(now);
                await SettleAsync();
                continue;
            }
            DateTimeOffset? next = new[] { _s.Data.AutoResumeAt, _s.ParkedOverdueAt() }.Where(t => t is not null).Min();
            Func<bool> wake = () => !_s.OnHold || _s.InterruptRequested || (_s.PendingRerun is not null && !_s.Paused)
                || _s.TerminalRequest is not null || _s.Data.PendingNudge is not null;
            if (next is { } due) await Workflow.WaitConditionAsync(wake, due > now ? due - now : TimeSpan.FromSeconds(1));
            else await Workflow.WaitConditionAsync(wake);
        }
    }

    /// <summary>A nudge is only a hint: the case re-checks the breaker and the tenant budget before an automatic resume.</summary>
    private async Task HandleHoldNudgeAsync(NudgeReason nudge)
    {
        if (_s.Name == CaseStateName.Parked && _s.Data.ParkReason is { } reason && reason.AutoResumes()
            && nudge is NudgeReason.BreakerClosed or NudgeReason.BudgetReset && _s.Data.AutoResumeAt is null)
        {
            try
            {
                ControlState control = await GetControlStateAsync();
                bool cleared = reason == ParkReason.LlmUnavailable ? !control.LlmBreakerOpen
                    : control.TenantBudget is TenantBudgetState.Normal or TenantBudgetState.TriageOnly;
                if (cleared)
                {
                    // Jittered batches: 10% of the parked cases every 5 min (Section 4.4).
                    _s = _s.WithAutoResumeScheduled(Workflow.UtcNow, Workflow.Random.Next(CaseLimits.AutoResumeBatches));
                    return;
                }
            }
            catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
            {
                Workflow.Logger.NotificationDebt("GetControlState", FailureClassifierType(e));
            }
        }
        else if (nudge == NudgeReason.NotificationDebt)
        {
            await ReconcileNotificationsAsync();
        }
        _s = _s.WithNudgeHandled();
    }

    /// <summary>Applies pending interrupts and re-runs that arrived while no child was running; true when the loop should restart.</summary>
    private async Task<bool> HandlePendingAsync()
    {
        if (_s.PendingRerun is { } rerun && !_s.Paused)
        {
            ArtifactRef? guidance = null;
            if (rerun.GuidanceRef is { } inbox)
            {
                IngestHumanTextRequest ingest = new(_s.ScopeFor(rerun.Phase), inbox, HumanTextKind.OperatorGuidance);
                guidance = (await Workflow.ExecuteActivityAsync((IIngestActivities a) => a.IngestHumanTextAsync(ingest), ActivityOptionsCatalog.Redaction)).RedactedRef;
            }
            _s = _s.Apply(new RerunRequested(rerun, guidance), Workflow.UtcNow);
            return true;
        }
        if (_s.InterruptRequested)
        {
            _s = _s.Apply(new PhaseInterrupted(_s.Interrupt), Workflow.UtcNow);
            return true;
        }
        if (_s.Data.PendingNudge is { } nudge && !_s.OnHold)
        {
            if (nudge == NudgeReason.NotificationDebt) await ReconcileNotificationsAsync();
            _s = _s.WithNudgeHandled();
            return true;
        }
        return false;
    }

    /// <summary><c>OpsSweeperWorkflow</c> found notification debt: refresh the card and clear the flag when it works.</summary>
    private async Task ReconcileNotificationsAsync()
    {
        if (await UpdateCardAsync())
        {
            _s = _s.WithNotificationDebt(false);
            Workflow.UpsertTypedSearchAttributes(AutoDevSearchAttributes.NotificationDebt.ValueSet(false));
        }
    }
}
