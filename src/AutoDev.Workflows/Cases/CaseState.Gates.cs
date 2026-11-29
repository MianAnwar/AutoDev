using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Cases;

public sealed partial record CaseState
{
    private CaseState OnGate(GateOutcome g, DateTimeOffset now)
    {
        IReadOnlyList<string> eligible = [.. new[] { Start.RequesterOid, g.Spec.CaseOwnerOid }.Concat(g.Spec.Eligible.Keys)
            .Where(o => o.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        CaseState s = (this with { OpenGateId = null, OpenGateKind = null, GateDrift = null })
            .Set(d => d with { EligibleOids = eligible, Calendar = g.Spec.Calendar })
            .Remember(g.DecisionRef);
        GateStatus status = g.Result.Status;
        if (status == GateStatus.Withdrawn && g.WithdrawnForDrift) return s.ReplanAfterDrift(g.DriftPin, "drift:gate_withdrawn", now);
        GateDecision? decisive = g.Decisive;
        return g.Kind switch
        {
            GateKind.Clarification => s.OnClarification(g, status, now),
            GateKind.DuplicateConfirmation => status switch
            {
                GateStatus.Decided when decisive?.Decision == DecisionKind.ConfirmDuplicate =>
                    s.Close(CaseStateName.Duplicate, "gate:ConfirmDuplicate", now, ThreadMessageKind.Duplicate),
                GateStatus.Withdrawn => s.Close(CaseStateName.Cancelled, "gate:Withdrawn", now, ThreadMessageKind.Cancelled),
                _ => s.ContinueAfterTriage($"gate:{(status == GateStatus.Expired ? "Expired" : "NotDuplicate")}", now),
            },
            GateKind.PlanApproval => s.OnPlanApproval(g, status, decisive, now),
            GateKind.ScopeChange => s.OnScopeDecision(g, status, now),
            GateKind.BudgetExtension => s.OnBudgetDecision(g, status, decisive, now),
            GateKind.Escalation => s.OnEscalationDecision(g, status, decisive, now),
            _ => throw new ArgumentOutOfRangeException(nameof(g), g.Kind, null),
        };
    }

    private CaseState OnClarification(GateOutcome g, GateStatus status, DateTimeOffset now)
    {
        switch (status)
        {
            case GateStatus.Answered:
                IReadOnlyList<InboxRef> answers = [.. g.Result.Decisions.Where(d => d.Decision == DecisionKind.Answer && d.CommentRef is not null)
                    .Select(d => d.CommentRef!)];
                return Set(d => d with { IntakeMessages = [.. d.IntakeMessages, .. answers] })
                    .EnterRun(CaseStateName.Triaging, newAttempt: true, "clarification_answered", "gate:Answered", now);
            case GateStatus.Expired:
                return Close(CaseStateName.Stale, "gate:Expired", now, ThreadMessageKind.StaleClosing);
            default:
                return Close(CaseStateName.Cancelled, $"gate:{status}", now, ThreadMessageKind.Cancelled);
        }
    }

    private CaseState OnPlanApproval(GateOutcome g, GateStatus status, GateDecision? decisive, DateTimeOffset now)
    {
        switch (status)
        {
            case GateStatus.Approved:
                IReadOnlyList<string> approvers = [.. g.Result.Decisions.Where(d => d.Decision == DecisionKind.Approve && d.Actor is not null)
                    .Select(d => d.Actor!.EntraOid).Distinct(StringComparer.Ordinal)];
                return Set(d => d with
                    {
                        ApprovedOptionId = decisive?.Option ?? d.RecommendedOptionId,
                        ApproverOids = approvers,
                        ApprovedAt = now,
                        ApprovedTier = g.Spec.Tier ?? d.Tier,
                        ScopePaths = g.OptionFacts is { } f && f.ScopePaths.Count > 0 ? f.ScopePaths : d.ScopePaths,
                        NewFiles = g.OptionFacts is { } f2 && f2.ScopePaths.Count > 0 ? f2.NewFiles : d.NewFiles,
                        PlannedDependencies = g.OptionFacts is { } f3 && f3.ScopePaths.Count > 0 ? f3.Dependencies : d.PlannedDependencies,
                        BoundAttempts = 0,
                        Feedback = [],
                        Counters = d.Counters with { ConsecutiveBudgetStops = 0, HeadMismatches = 0 },
                    })
                    .PrepareRun(PhaseKind.Implement, newAttempt: true)
                    .Set(d => d with
                    {
                        LeaseTarget = CaseStateName.Implementing, LeaseRequestedId = null, LeaseRequestedAt = null,
                        NeedsDriftCheck = d.Repo is not null, DriftCheckFor = CaseStateName.AwaitingRepoLease,
                    })
                    .Go(CaseStateName.AwaitingRepoLease, "gate:Approved", now);
            case GateStatus.ChangesRequested:
                if (Data.Counters.ChangeRequests >= CaseLimits.ChangeRequests) return Escalate("change_requests_exhausted", now);
                return Set(d => d with { Counters = d.Counters with { ChangeRequests = d.Counters.ChangeRequests + 1 }, GuidanceRef = g.CommentRef })
                    .EnterRun(CaseStateName.Planning, newAttempt: true, "replan", "gate:ChangesRequested", now);
            case GateStatus.Rejected:
                return Close(CaseStateName.Rejected, "gate:Rejected", now, ThreadMessageKind.Rejected)
                    .Emit(new CaseAction(CaseActionKind.TransitionJira, "jira-wont-do") { JiraTarget = Contracts.Activities.JiraTarget.WontDo });
            case GateStatus.Decided when decisive?.Decision == DecisionKind.DeclineImplementation:
                return Close(CaseStateName.ProposalOnly, "gate:DeclineImplementation", now, ThreadMessageKind.ProposalOnly);
            case GateStatus.Expired:
                return Close(CaseStateName.Stale, "gate:Expired", now, ThreadMessageKind.StaleClosing);
            default:
                return Escalate("approval_withdrawn", now);
        }
    }

    private CaseState OnScopeDecision(GateOutcome g, GateStatus status, DateTimeOffset now)
    {
        switch (status)
        {
            case GateStatus.Approved:
                CaseStateName target = Data.ResumeTo == CaseStateName.Revising ? CaseStateName.Revising : CaseStateName.Implementing;
                IReadOnlyList<string> widened = [.. Data.ScopePaths.Concat(Data.RequestedScopePaths).Distinct(StringComparer.Ordinal)];
                IReadOnlyList<string> approvers = [.. g.Result.Decisions.Where(d => d.Decision == DecisionKind.Approve && d.Actor is not null)
                    .Select(d => d.Actor!.EntraOid)];
                return Set(d => d with
                    {
                        ScopePaths = widened,
                        PlanSha256 = g.Spec.PlanSha256.Length > 0 ? g.Spec.PlanSha256 : d.PlanSha256,
                        ApprovedTier = g.Spec.Tier ?? d.RecomputedTier ?? d.ApprovedTier,
                        ApprovedAt = now,
                        ApproverOids = [.. d.ApproverOids.Union(approvers, StringComparer.Ordinal)],
                        RequestedScopePaths = [],
                        RecomputedTier = null,
                        ResumeTo = null,
                        RevisionStep = target == CaseStateName.Revising ? PhaseKind.Implement : d.RevisionStep,
                    })
                    // From the stored patch on a fresh sandbox; the next attempt at the next effort (Section 4.4).
                    .EnterRun(target, newAttempt: true, "scope_approved", "gate:Approved", now);
            case GateStatus.Expired:
                return Escalate("scope_change_expired", now);
            case GateStatus.Rejected or GateStatus.ChangesRequested:
                return Set(d => d with { RequestedScopePaths = [], ResumeTo = null, GuidanceRef = g.CommentRef })
                    .EnterRun(CaseStateName.Planning, newAttempt: true, "replan", $"gate:{status}", now);
            default:
                return Escalate("scope_change_withdrawn", now);
        }
    }

    private CaseState OnBudgetDecision(GateOutcome g, GateStatus status, GateDecision? decisive, DateTimeOffset now)
    {
        if (status != GateStatus.Approved) return Escalate(status == GateStatus.Expired ? "budget_extension_expired" : "budget_extension_rejected", now);
        decimal newCap = decisive?.NewCapUsd ?? g.Spec.Budget?.CurrentCapUsd + g.Spec.Budget?.RequestedIncrementUsd ?? Data.CaseCapUsd;
        string? approver = decisive?.Actor?.EntraOid;
        // The approved decision is what a later AdjustBudget for this gate may re-apply, and nothing else (finding SEC-4).
        BudgetGate recorded = (BudgetGate is { } open && open.GateId == g.GateId ? open : Cases.BudgetGate.Opened(g.Spec))
            with { ApprovedCapUsd = newCap, ApproverOid = approver };
        return (this with { BudgetGate = recorded }).ApplyBudget(newCap, g.GateId, approver, now).ResumeAfterBudget("gate:Approved", now);
    }

    private CaseState ApplyBudget(decimal newCap, string gateId, string? approverOid, DateTimeOffset now) =>
        Set(d => d with { CaseCapUsd = Math.Max(d.CaseCapUsd, newCap), PendingBudget = null })
            .Emit(new CaseAction(CaseActionKind.AdjustBudget, $"budget-extension:{gateId}")
            {
                NewCapUsd = newCap, BudgetReason = BudgetAdjustmentReason.ExtensionApproved, GateId = gateId, AssigneeOid = approverOid,
            });

    private CaseState ResumeAfterBudget(string trigger, DateTimeOffset now)
    {
        CaseStateName resumeTo = Data.ResumeTo ?? CaseStateName.Escalated;
        CaseState cleared = Set(d => d with { ResumeTo = null });
        return PhaseOf(resumeTo, Data.RevisionStep) is not null
            ? cleared.EnterRun(resumeTo, newAttempt: false, "budget_extended", trigger, now)
            : cleared.Go(resumeTo, trigger, now);
    }

    private CaseState OnEscalationDecision(GateOutcome g, GateStatus status, GateDecision? decisive, DateTimeOffset now)
    {
        if (status == GateStatus.Expired) return Close(CaseStateName.Abandoned, "gate:Expired", now, ThreadMessageKind.Abandoned);
        if (status != GateStatus.Decided || decisive is null) return Close(CaseStateName.Abandoned, $"gate:{status}", now, ThreadMessageKind.Abandoned);
        CaseStateName from = Data.EscalatedFrom ?? CaseStateName.Escalated;
        switch (decisive.Decision)
        {
            case DecisionKind.GrantAttempts when !Data.Counters.ExtraAttemptsGranted
                    && from is CaseStateName.Implementing or CaseStateName.Verifying:
                return Set(d => d with { Counters = d.Counters with { ExtraAttemptsGranted = true, ConsecutiveBudgetStops = 0 }, EscalatedFrom = null })
                    .EnterRun(CaseStateName.Implementing, newAttempt: true, "attempts_granted", "gate:GrantAttempts", now);
            case DecisionKind.RerunInvestigation:
                return Set(d => d with { GuidanceRef = g.CommentRef, EscalatedFrom = null, InvestigationRetries = 0 })
                    .EnterRun(CaseStateName.Investigating, newAttempt: true, "rerun_guidance", "gate:RerunInvestigation", now);
            case DecisionKind.Replan:
                return Set(d => d with { GuidanceRef = g.CommentRef, EscalatedFrom = null })
                    .EnterRun(CaseStateName.Planning, newAttempt: true, "replan", "gate:Replan", now);
            case DecisionKind.TakeOver:
                return Close(CaseStateName.HandedOff, "gate:TakeOver", now, ThreadMessageKind.HandedOff)
                    .Emit(new CaseAction(CaseActionKind.AssignJira, "jira-handoff") { AssigneeOid = decisive.Actor?.EntraOid ?? CaseOwnerOid },
                        new CaseAction(CaseActionKind.TransitionJira, "jira-handoff-status") { JiraTarget = Contracts.Activities.JiraTarget.Triaged });
            default:
                return Close(CaseStateName.Abandoned, $"gate:{decisive.Decision}", now, ThreadMessageKind.Abandoned);
        }
    }

    /// <summary>Drift on scoped files re-plans from the new pin and voids the approval (Sections 4.4 and 4.6).</summary>
    private CaseState ReplanAfterDrift(RepoPin? newPin, string trigger, DateTimeOffset now) =>
        Set(d => d with
            {
                Repo = newPin ?? d.Repo, ApprovedAt = null, ApproverOids = [], NeedsDriftCheck = false, DriftCheckFor = null,
                LeaseTarget = null, RepinOnly = false,
            })
            .EnterRun(CaseStateName.Planning, newAttempt: true, "drift_replan", trigger, now);

    private CaseState OnDrift(DriftResult drift, DateTimeOffset now)
    {
        CaseState cleared = Set(d => d with { NeedsDriftCheck = false, DriftCheckFor = null });
        if (!drift.Drifted) return cleared.Set(d => d with { RepinOnly = false });
        RepoPin? pin = drift.NewPin ?? (Data.Repo is { } current ? current with { BaseSha = drift.CurrentHeadSha, PinnedAt = now } : null);
        if (Data.RepinOnly) return cleared.Set(d => d with { Repo = pin, RepinOnly = false });
        if (drift.ChangedScopedPaths.Count == 0) return cleared.Set(d => d with { Repo = pin });
        return cleared.ReplanAfterDrift(pin, "drift:scoped_files_changed", now);
    }

    private CaseState OnLeaseWait(LeaseWait wait, DateTimeOffset now)
    {
        if (wait == LeaseWait.Granted && Data.Lease is not null)
        {
            CaseStateName target = Data.LeaseTarget ?? CaseStateName.Implementing;
            return Set(d => d with { LeaseTarget = null, LeaseRequestedId = null, LeaseRequestedAt = null })
                .Go(target, "signal:RepoLeaseGranted", now);
        }
        if (Data.LeaseRequestedAt is { } at && now - at >= CaseLimits.LeaseWaitLimit)
            return Escalate("lease_wait_exceeded", now)
                .Emit(new CaseAction(CaseActionKind.OpsNotice, Key("lease-wait", now)) { OpsNotice = OpsNoticeKind.LeaseWaitExceeded });
        return this;
    }
}
