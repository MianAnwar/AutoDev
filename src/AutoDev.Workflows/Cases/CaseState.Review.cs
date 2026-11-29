using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Cases;

public sealed partial record CaseState
{
    /// <summary>
    /// A webhook hint or a revise command is waiting (InReview wakes on it). A revise command whose read failed waits for
    /// <see cref="ReviseRetryAt"/> instead.
    /// </summary>
    public bool HasExternalHint => Data.PrHint || (Data.ReviseCommentId is not null && ReviseRetryAt is null);

    /// <summary>A pending <c>/autodev revise</c> comment may be read now (finding WF-7).</summary>
    public bool ReviseDue(DateTimeOffset now) => Data.ReviseCommentId is not null && (ReviseRetryAt is not { } at || now >= at);

    /// <summary>
    /// The time until the next timer of a waiting state (Section 4.2 CaseWorkflow timers): PR reconcile every 6 h, nudges
    /// at 2 and 7 business days, CI re-run follow-up after 4 business hours, stale notice at 30 days, and escalation
    /// after 24 h in the lease queue.
    /// </summary>
    public TimeSpan NextTimerDue(DateTimeOffset now)
    {
        var due = new List<DateTimeOffset>();
        if (Name == CaseStateName.AwaitingRepoLease)
        {
            due.Add((Data.LeaseRequestedAt ?? now) + CaseLimits.LeaseWaitLimit);
        }
        else if (Name == CaseStateName.InReview)
        {
            due.Add(now + CaseLimits.PrReconcileEvery);
            due.Add((Data.LastPrActivityAt ?? Data.PrOpenedAt ?? now) + CaseLimits.PrStaleAfter);
            if (NextNudgeAt() is { } nudge) due.Add(nudge);
            if (CiRerunDueAt() is { } ci) due.Add(ci);
            if (ReviseRetryAt is { } retry) due.Add(retry);
        }
        else
        {
            due.Add(now + CaseLimits.PrReconcileEvery);
        }
        DateTimeOffset first = due.Min();
        return first <= now ? TimeSpan.FromSeconds(1) : first - now;
    }

    private DateTimeOffset? NextNudgeAt() => Data.PrOpenedAt is { } opened && Data.PrNudgesSent < CaseLimits.PrNudgeBusinessDays.Count
        ? Calendar.AddBusinessDays(opened, CaseLimits.PrNudgeBusinessDays[Data.PrNudgesSent])
        : null;

    private DateTimeOffset? CiRerunDueAt() => Data.CiRerunRequestedAt is { } at && !Data.CiRerunOverdueNotified
        ? Calendar.AddBusinessTime(at, CaseLimits.CiRerunWait)
        : null;

    private CaseState OnPrState(PrState pr, DateTimeOffset now)
    {
        CaseState s = Set(d => d with
        {
            PrHint = false,
            LastPrActivityAt = pr.LastActivityAt is { } activity && activity > (d.LastPrActivityAt ?? DateTimeOffset.MinValue) ? activity : d.LastPrActivityAt,
            // A new CI run after the re-run request settles the follow-up.
            CiRerunRequestedAt = pr.LatestCiRunId is { } run && run != d.CiRerunRunId && d.CiRerunRunId is not null ? null : d.CiRerunRequestedAt,
            CiRerunRunId = pr.LatestCiRunId is { } run2 && run2 != d.CiRerunRunId && d.CiRerunRunId is not null ? null : d.CiRerunRunId,
        });
        return pr.State switch
        {
            PrLifecycle.Merged => s.Close(CaseStateName.Completed, "pr:merged", now, ThreadMessageKind.Completed)
                .Emit(new CaseAction(CaseActionKind.TransitionJira, "jira-done") { JiraTarget = Contracts.Activities.JiraTarget.Done }),
            PrLifecycle.Closed => s.Close(CaseStateName.ClosedUnmerged, "pr:closed", now, ThreadMessageKind.ClosedUnmerged)
                .Emit(new CaseAction(CaseActionKind.TransitionJira, "jira-closed") { JiraTarget = Contracts.Activities.JiraTarget.Closed }),
            _ => s,
        };
    }

    /// <summary>True when <paramref name="pr"/> shows a failed CI run that has not been triaged yet.</summary>
    public bool NeedsCiTriage(PrState pr) => pr.State == PrLifecycle.Open && pr.LatestCi is CiConclusion.Failure or CiConclusion.TimedOut
        && pr.LatestCiRunId is { } run && run != Data.LastCiRunId && pr.HeadSha == (Data.PrHeadSha ?? pr.HeadSha);

    private CaseState OnCiTriaged(CiTriaged ci, DateTimeOffset now)
    {
        CaseState s = OnPrState(ci.Pr, now).Remember(ci.TriageRef, ci.SummaryRef).Set(d => d with { LastCiRunId = ci.RunId });
        if (s.IsTerminal) return s;
        if (ci.Class == CiTriageClass.CausedByChange)
        {
            if (Data.Counters.CiRepairs >= CaseLimits.CiRepairs)
                return s.Emit(CaseAction.Thread(ThreadMessageKind.RevisionAbandoned, $"ci-repairs-exhausted:{ci.RunId}", "ci_repairs_exhausted"));
            // Within the approved scope and tier: Revising with the CI logs as feedback (Section 4.4).
            return s.Set(d => d with
                {
                    Counters = d.Counters with { CiRepairs = d.Counters.CiRepairs + 1, ConsecutiveBudgetStops = 0 },
                    Feedback = new[] { ci.TriageRef, ci.SummaryRef }.OfType<ArtifactRef>().ToList(),
                    RevisionStep = PhaseKind.Implement,
                    BoundAttempts = 0,
                })
                .EnterRun(CaseStateName.Revising, newAttempt: true, "ci_repair", "ci:caused_by_change", now);
        }
        // Flaky, infrastructure or pre-existing: ask the case owner to re-run once; AutoDev has no Actions permission.
        return s.Set(d => d with { CiRerunRunId = ci.RunId, CiRerunRequestedAt = now, CiRerunOverdueNotified = false })
            .Emit(new CaseAction(CaseActionKind.RequestCiRerun, $"ci-rerun:{ci.RunId}") { RunId = ci.RunId },
                CaseAction.Thread(ThreadMessageKind.CiRerunRequested, $"ci-rerun-thread:{ci.RunId}", ci.Class.ToString()));
    }

    private CaseState OnReviewTimer(DateTimeOffset now)
    {
        if (Name == CaseStateName.AwaitingRepoLease) return OnLeaseWait(LeaseWait.TimerDue, now);
        if (Name != CaseStateName.InReview) return this;
        if (now - (Data.LastPrActivityAt ?? Data.PrOpenedAt ?? now) >= CaseLimits.PrStaleAfter)
            return Emit(CaseAction.Thread(ThreadMessageKind.StalePr, "stale-pr")).Close(CaseStateName.Abandoned, "timer:pr_stale", now, ThreadMessageKind.Abandoned);
        CaseState s = this;
        if (CiRerunDueAt() is { } ci && ci <= now)
        {
            s = s.Set(d => d with { CiRerunOverdueNotified = true })
                .Emit(CaseAction.Thread(ThreadMessageKind.CiRerunOverdue, $"ci-rerun-overdue:{Data.CiRerunRunId}"));
        }
        if (NextNudgeAt() is { } nudge && nudge <= now)
        {
            s = s.Set(d => d with { PrNudgesSent = d.PrNudgesSent + 1 })
                .Emit(CaseAction.Thread(ThreadMessageKind.PrNudge, $"pr-nudge:{Data.PrNudgesSent + 1}"));
        }
        return s;
    }

    private CaseState OnRevisionIntake(RevisionIntake revision, DateTimeOffset now)
    {
        // The PR or the comment could not be read: stay InReview and read it again with the next reconcile (Section 10.6:
        // FetchPrState never parks; finding WF-7).
        if (revision.ReadFailed) return this with { ReviseRetryAt = now + CaseLimits.PrReconcileEvery };
        CaseState s = (revision.Pr is { } pr ? OnPrState(pr, now) : this).Set(d => d with { ReviseCommentId = null, ReviseRequestedBy = null })
            with { ReviseRetryAt = null };
        if (s.IsTerminal) return s;
        if (!revision.Accepted)
        {
            return revision.RejectionReason == "out_of_scope"
                ? s.RequestScopeForRevision(revision.ScopePaths, now)
                : s;
        }
        if (!CanRevise)
            return s.Emit(CaseAction.Thread(ThreadMessageKind.RevisionAbandoned, Key("revision-rounds", now), "revision_rounds_exhausted"));
        return s.Remember(revision.RevisionRef)
            .Set(d => d with
            {
                Counters = d.Counters with { RevisionRounds = d.Counters.RevisionRounds + 1, ConsecutiveBudgetStops = 0 },
                Feedback = revision.RevisionRef is { } r ? [r] : [],
                RevisionStep = PhaseKind.Implement,
                BoundAttempts = 0,
            })
            .EnterRun(CaseStateName.Revising, newAttempt: true, "revision", "pr:revise", now);
    }

    private CaseState RequestScopeForRevision(IReadOnlyList<string> paths, DateTimeOffset now)
    {
        IReadOnlyList<string> extra = [.. paths.Except(Data.ScopePaths, StringComparer.Ordinal)];
        return RequestScope(extra, "revision_out_of_scope", null, now, CaseStateName.Revising);
    }

    /// <summary>Artifact types written downstream of <paramref name="phase"/>; a re-run marks them superseded (Section 4.7).</summary>
    private static IReadOnlyList<string> DownstreamTypes(PhaseKind phase) => phase switch
    {
        PhaseKind.Intake => [ArtifactTypes.IntakeCaseBrief, ArtifactTypes.IntakeQuestions, .. DownstreamTypes(PhaseKind.Investigate)],
        PhaseKind.Investigate => [ArtifactTypes.InvestigationReport, ArtifactTypes.ImpactAnalysis, ArtifactTypes.ReproPatch,
            ArtifactTypes.ReproResult, ArtifactTypes.DiagnosisReport, .. DownstreamTypes(PhaseKind.Plan)],
        PhaseKind.Plan => [ArtifactTypes.PlanOptions, ArtifactTypes.PlanCritique, ArtifactTypes.PlanRisk, ArtifactTypes.ProposalPackage,
            .. DownstreamTypes(PhaseKind.Implement)],
        PhaseKind.Implement => [ArtifactTypes.ImplChangeset, ArtifactTypes.ImplResult, .. DownstreamTypes(PhaseKind.Verify)],
        PhaseKind.Verify => [ArtifactTypes.VerifyReport, ArtifactTypes.ReviewFindings],
        _ => [],
    };
}
