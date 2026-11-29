using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;

namespace AutoDev.Workflows.Cases;

public sealed partial record CaseState
{
    /// <summary>
    /// The pure transition function of spec Section 4.4: applies one step result and returns the next state with the
    /// side effects to perform in <see cref="Outbox"/>. <paramref name="now"/> is <c>Workflow.UtcNow</c>. A result that lands
    /// while Paused or Parked, or with a Cancel or TakeOver pending, never moves the case forward (<see cref="HoldsOutcome"/>).
    /// </summary>
    public CaseState Apply(object outcome, DateTimeOffset now)
    {
        CaseState start = this with { Entered = false };
        if (start.HoldsOutcome(outcome)) return start.Hold(outcome, now);
        return outcome switch
        {
            CaseCardPosted card => start.OnCardPosted(card, now),
            IntakeOutcome intake => start.OnIntake(intake, now),
            InvestigationOutcome investigation => start.OnInvestigation(investigation, now),
            PlanningOutcome planning => start.OnPlanning(planning, now),
            ImplOutcome implementation => start.OnImplementation(implementation, now),
            VerifyOutcome verification => start.OnVerification(verification, now),
            PrPublication publication => start.OnPublish(publication, now),
            GateOutcome gate => start.OnGate(gate, now),
            DriftResult drift => start.OnDrift(drift, now),
            LeaseWait wait => start.OnLeaseWait(wait, now),
            PrState pr => start.OnPrState(pr, now),
            PrReadFailed => start,
            ReviewTimerDue timer => start.OnReviewTimer(timer.At),
            RevisionIntake revision => start.OnRevisionIntake(revision, now),
            CiTriaged ci => start.OnCiTriaged(ci, now),
            PhaseInterrupted interrupted => start.OnInterrupted(interrupted, now),
            RerunRequested rerun => start.OnRerun(rerun, now),
            InfrastructureFault fault => start.OnFault(fault, now),
            BudgetWaitRequired budget => start.EnterBudgetWait(budget.EstimateUsd, now),
            ImplementBlocked blocked => start.OnImplementBlocked(blocked, now),
            SecurityRejected rejected => start.Go(CaseStateName.Cancelled, $"security:{rejected.ReasonCode}", now),
            _ => throw new ArgumentException($"No transition for {outcome.GetType().Name}", nameof(outcome)),
        };
    }

    /// <summary>Moves to <paramref name="next"/>; entering Implementing or Publishing arms the drift check (Section 4.6).</summary>
    private CaseState Go(CaseStateName next, string trigger, DateTimeOffset now)
    {
        bool changed = next != Name;
        CaseState moved = this with
        {
            Data = Data with { State = next, StateEnteredAt = changed ? now : Data.StateEnteredAt },
            Entered = changed || Entered,
            EnteredFrom = changed ? Name : EnteredFrom,
            LastTrigger = trigger,
        };
        if (next is CaseStateName.Implementing or CaseStateName.Publishing && Data.Repo is not null)
            moved = moved.Set(d => d with { NeedsDriftCheck = true, DriftCheckFor = next });
        if (changed && !next.IsTerminal()) moved = moved.Emit(CaseAction.Card(Key("card", now)));
        return moved;
    }

    /// <summary>Counts the next run of <paramref name="phase"/>: a new attempt (or plan version), or an <c>.r{m}</c> re-run.</summary>
    private CaseState PrepareRun(PhaseKind phase, bool newAttempt, bool countsTowardBound = true)
    {
        string slug = phase.Slug();
        IReadOnlyDictionary<string, int> attempts = Data.PhaseAttempts;
        IReadOnlyDictionary<string, int> infra = Data.InfraReruns;
        int planVersion = Data.PlanVersion;
        int bound = Data.BoundAttempts;
        if (!newAttempt)
        {
            infra = With(infra, slug, InfraRerun(phase) + 1);
        }
        else if (phase == PhaseKind.Plan)
        {
            planVersion++;
            attempts = With(attempts, slug, planVersion);
            infra = With(infra, slug, 0);
        }
        else if (phase == PhaseKind.Verify)
        {
            attempts = With(attempts, slug, Attempt(PhaseKind.Implement));
            infra = With(infra, slug, 0);
        }
        else
        {
            int current = Data.PhaseAttempts.TryGetValue(slug, out int n) ? n : 0;
            attempts = With(attempts, slug, current + 1);
            infra = With(infra, slug, 0);
            if (phase == PhaseKind.Implement && countsTowardBound) bound++;
        }
        return Set(d => d with { PhaseAttempts = attempts, InfraReruns = infra, PlanVersion = planVersion, BoundAttempts = bound });
    }

    /// <summary>
    /// Enters a phase-running state. States that need a lease go through AwaitingRepoLease first when none is held
    /// (Section 10.2: a fresh lease and sandbox on exit from any wait).
    /// </summary>
    private CaseState EnterRun(CaseStateName target, bool newAttempt, string reason, string trigger, DateTimeOffset now, bool countsTowardBound = true)
    {
        PhaseKind phase = PhaseOf(target, Data.RevisionStep) ?? throw new ArgumentException($"{target} runs no phase", nameof(target));
        CaseState prepared = PrepareRun(phase, newAttempt, countsTowardBound) with { RunReason = reason };
        if (target.UsesLease() && prepared.Data.Lease is null)
        {
            return prepared.Set(d => d with { LeaseTarget = target, LeaseRequestedId = null, LeaseRequestedAt = null })
                .Go(CaseStateName.AwaitingRepoLease, trigger, now);
        }
        return prepared.Go(target, trigger, now);
    }

    /// <summary>Re-runs the phase of the current state from its inputs once after <c>Incomplete</c>; a second one escalates.</summary>
    private CaseState IncompleteRerun(DateTimeOffset now)
    {
        PhaseKind phase = PhaseOf(Name, Data.RevisionStep) ?? throw new InvalidOperationException($"{Name} runs no phase");
        string slug = phase.Slug();
        int used = Data.Counters.IncompleteReruns.TryGetValue(slug, out int n) ? n : 0;
        if (used >= CaseLimits.IncompleteReruns) return Escalate($"{slug}_incomplete", now);
        return Set(d => d with { Counters = d.Counters with { IncompleteReruns = With(d.Counters.IncompleteReruns, slug, used + 1) } })
            .EnterRun(Name, newAttempt: false, "incomplete_rerun", "outcome:Incomplete", now);
    }

    /// <summary>A human owns the next decision (Section 4.4): Escalation gate with partial artifacts.</summary>
    private CaseState Escalate(string reason, DateTimeOffset now)
    {
        CaseStateName from = Name == CaseStateName.Escalated ? Data.EscalatedFrom ?? Name : Name;
        CaseState escalated = Set(d => d with { EscalatedFrom = from, EscalationReason = reason })
            .Go(CaseStateName.Escalated, $"escalate:{reason}", now)
            .Emit(CaseAction.Thread(ThreadMessageKind.Escalated, Key("escalated", now), reason));
        if (Data.Jira is not null && CaseOwnerOid.Length > 0)
        {
            escalated = escalated.Emit(
                new CaseAction(CaseActionKind.AssignJira, Key("jira-assign", now)) { AssigneeOid = CaseOwnerOid },
                new CaseAction(CaseActionKind.CommentJira, Key("jira-escalated", now)) { JiraComment = JiraCommentKind.Escalated });
        }
        return escalated;
    }

    /// <summary>Closes the case. A PR that exists gets a comment and <c>autodev:stopped</c> when the case stops (Section 10.5).</summary>
    private CaseState Close(CaseStateName terminal, string trigger, DateTimeOffset now, ThreadMessageKind? message = null)
    {
        CaseState closed = Go(terminal, trigger, now);
        if (message is { } kind) closed = closed.Emit(CaseAction.Thread(kind, Key(terminal.ToString().ToLowerInvariant(), now)));
        if (Data.Pr is not null && terminal is CaseStateName.Cancelled or CaseStateName.HandedOff or CaseStateName.Abandoned)
            closed = closed.Emit(new CaseAction(CaseActionKind.StopPr, $"stopped:{terminal}"));
        if (Data.HasSoftClaim)
            closed = closed.Emit(new CaseAction(CaseActionKind.DropSoftClaim, "drop-claim")).Set(d => d with { HasSoftClaim = false });
        // Learning needs something to learn from: cases closed before investigation (out of scope, duplicate) skip it.
        if (!Start.Synthetic && (Data.Mode is not null || Data.Repo is not null))
            closed = closed.Emit(new CaseAction(CaseActionKind.StartLearning, "learning"));
        return closed.Emit(CaseAction.Card(Key("card", now)));
    }

    /// <summary>Infrastructure retries exhausted or a non-retryable fault (Section 10.5): park with the reason.</summary>
    private CaseState Park(ParkReason reason, string errorType, DateTimeOffset now)
    {
        CaseStateName prior = Name.IsOverlay() ? Data.PriorState ?? CaseStateName.Received : Name;
        CaseState parked = Set(d => d with
            {
                PriorState = prior, ParkReason = reason, ParkErrorType = errorType, ParkedAt = now,
                AutoResumeAt = null, ParkedOverdueNotified = false, PendingNudge = null,
            })
            .Go(CaseStateName.Parked, $"park:{errorType}", now)
            .Emit(CaseAction.Thread(ThreadMessageKind.Parked, Key("parked", now), reason.ToString()),
                new CaseAction(CaseActionKind.OpsNotice, Key("ops-parked", now)) { OpsNotice = OpsNoticeKind.Parked, ReasonCode = errorType });
        if (reason == ParkReason.DlpBlocked)
        {
            parked = parked.Emit(
                new CaseAction(CaseActionKind.PrivacyTicket, Key("dlp-ticket", now)) { Ticket = PrivacyTicketKind.DlpBlocked },
                new CaseAction(CaseActionKind.Guardrail, Key("dlp-blocked", now)) { Guardrail = GuardrailEventType.DlpBlocked });
        }
        return parked;
    }

    /// <summary>
    /// Leaves an overlay for the prior state (Section 4.4): machine states re-run the interrupted phase from its inputs
    /// (<c>.r{m}</c>, not counted toward the bound), via AwaitingRepoLease when the state needs a lease.
    /// </summary>
    private CaseState ResumeInto(CaseStateName prior, string reason, string trigger, DateTimeOffset now)
    {
        CaseState cleared = Set(d => d with
        {
            PriorState = null, ParkReason = null, ParkErrorType = null, ParkedAt = null, PauseLevel = null, PauseCommandId = null,
            AutoResumeAt = null, PendingNudge = null, ParkedOverdueNotified = false,
        }) with { Interrupt = InterruptReason.None };
        if (PhaseOf(prior, Data.RevisionStep) is not null)
            return cleared.EnterRun(prior, newAttempt: false, reason, trigger, now);
        if (prior == CaseStateName.AwaitingRepoLease)
            return cleared.Set(d => d with { LeaseRequestedId = null, LeaseRequestedAt = null }).Go(prior, trigger, now);
        return cleared.Go(prior, trigger, now);
    }

    /// <summary>Projected spend exceeds the cap: wait for a BudgetExtension, then re-run the interrupted phase (Section 10.10).</summary>
    private CaseState EnterBudgetWait(decimal estimateUsd, DateTimeOffset now)
    {
        CaseStateName resumeTo = Name.IsOverlay() ? Data.PriorState ?? Name : Name;
        return Set(d => d with
            {
                ResumeTo = resumeTo,
                PendingBudget = new Contracts.Gates.BudgetRequestInfo(d.SpentUsd, estimateUsd,
                    Math.Max(estimateUsd, d.TierCapUsd > 0 ? d.TierCapUsd / 2 : estimateUsd), d.TierCapUsd, d.CaseCapUsd),
            })
            .Go(CaseStateName.AwaitingBudgetApproval, "budget:projected_over_cap", now);
    }

    private CaseState OnCardPosted(CaseCardPosted card, DateTimeOffset now)
    {
        CaseState posted = card.Card is { } posted1 ? Set(d => d with { CaseCard = posted1 }) : Set(d => d with { NotificationDebt = true });
        return posted.EnterRun(CaseStateName.Triaging, newAttempt: true, "first", "case_started", now);
    }

    private CaseState OnFault(InfrastructureFault fault, DateTimeOffset now)
    {
        if (fault.IsCaseBudget && Name is CaseStateName.Investigating or CaseStateName.Planning or CaseStateName.Implementing
                or CaseStateName.Verifying or CaseStateName.Revising)
            return EnterBudgetWait(0, now);
        return Park(fault.Reason, fault.ErrorType, now);
    }

    private CaseState OnImplementBlocked(ImplementBlocked blocked, DateTimeOffset now)
    {
        if (blocked.Level is { } level)
        {
            return Set(d => d with { PriorState = Name, PauseLevel = level, PauseCommandId = blocked.CommandId })
                .Go(CaseStateName.Paused, $"control:{blocked.ReasonCode}", now)
                .Emit(CaseAction.Thread(ThreadMessageKind.Paused, Key("paused", now), blocked.ReasonCode));
        }
        // Approval validity lapsed: the same plan needs a fresh decision.
        return Set(d => d with { ApprovedAt = null, ApproverOids = [] }).Go(CaseStateName.AwaitingApproval, $"approval:{blocked.ReasonCode}", now);
    }
}
