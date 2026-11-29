using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Phases;

namespace AutoDev.Workflows.Cases;

public sealed partial record CaseState
{
    private CaseState OnIntake(IntakeOutcome o, DateTimeOffset now)
    {
        CaseState s = Spend(o.SpentUsd).Remember(o.BriefRef, o.QuestionsRef, o.RoutingRef, o.DuplicateVerdictRef, o.SafetyFlagsRef, o.QuarantineRef);
        if (o.InjectionFlagged) s = s.Set(d => d with { InjectionFlagged = true });
        if (o.PhiFound) s = s.EmitPrivacy(PrivateNoticeKind.PhiFound, PrivacyTicketKind.PhiFound, GuardrailEventType.PhiIn, now);
        if (o.SecretFound) s = s.EmitPrivacy(PrivateNoticeKind.SecretFound, PrivacyTicketKind.SecretFound, GuardrailEventType.Secret, now);
        switch (o.Kind)
        {
            case IntakeOutcomeKind.Incomplete:
                return s.IncompleteRerun(now);
            case IntakeOutcomeKind.NeedsClarification:
                if (Data.Counters.ClarificationRounds >= CaseLimits.ClarificationRounds) return s.Escalate("clarification_rounds_exhausted", now);
                return s.Set(d => d with { Counters = d.Counters with { ClarificationRounds = d.Counters.ClarificationRounds + 1 } })
                    .Go(CaseStateName.AwaitingClarification, "outcome:NeedsClarification", now);
            case IntakeOutcomeKind.OutOfScope when o.OutOfScopeReason == IntakeWorkflow.ScreenWithheldReason:
                // The screen withheld the message: nothing reached triage, so the triage owner decides (Section 2.3 row 6).
                return s.Escalate(IntakeWorkflow.ScreenWithheldReason, now);
            case IntakeOutcomeKind.OutOfScope:
                return s.Close(CaseStateName.OutOfScope, "outcome:OutOfScope", now)
                    .Emit(CaseAction.Thread(ThreadMessageKind.OutOfScope, Key("out-of-scope", now), o.OutOfScopeReason));
        }
        s = s.WithTriage(o);
        if (o.Kind == IntakeOutcomeKind.Duplicate && o.DuplicateConfidence >= CaseLimits.DuplicateConfidence)
            return s.Go(CaseStateName.AwaitingDuplicateConfirmation, "outcome:Duplicate", now);
        return s.ContinueAfterTriage("outcome:Ready", now);
    }

    private CaseState WithTriage(IntakeOutcome o) => Set(d => d with
    {
        Kind = o.CaseKind ?? d.Kind,
        Routing = o.Routing ?? d.Routing,
        Autonomy = o.Routing?.Autonomy ?? d.Autonomy,
        SecuritySensitive = d.SecuritySensitive || o.SecuritySensitive || (o.Routing?.SecuritySensitive ?? false),
        PolicyVersion = o.Routing?.PolicyVersion ?? d.PolicyVersion,
        EligibleOids = o.Routing?.CaseOwnerOid is { } owner && !d.EligibleOids.Contains(owner) ? [.. d.EligibleOids, owner] : d.EligibleOids,
    });

    private CaseState EmitPrivacy(PrivateNoticeKind notice, PrivacyTicketKind ticket, GuardrailEventType guardrail, DateTimeOffset now) => Emit(
        new CaseAction(CaseActionKind.PrivateNotice, Key($"notice-{notice}", now)) { Notice = notice },
        new CaseAction(CaseActionKind.PrivacyTicket, Key($"ticket-{ticket}", now)) { Ticket = ticket, Refs = Latest(ArtifactTypes.IntakeRedactionReport) is { } r ? [r] : [] },
        new CaseAction(CaseActionKind.Guardrail, Key($"guardrail-{guardrail}", now)) { Guardrail = guardrail });

    /// <summary>The <c>Ready</c> rows of Section 4.4, also taken after [Not a duplicate] or an expired duplicate gate.</summary>
    private CaseState ContinueAfterTriage(string trigger, DateTimeOffset now)
    {
        if (Data.Routing is { InScope: false } routing)
            return Close(CaseStateName.OutOfScope, trigger, now)
                .Emit(CaseAction.Thread(ThreadMessageKind.OutOfScope, Key("out-of-scope", now), routing.OutOfScopeReason ?? "not_in_scope"));
        if (Data.Kind is CaseKind.Question or CaseKind.Other or null)
            return Close(CaseStateName.OutOfScope, trigger, now)
                .Emit(CaseAction.Thread(ThreadMessageKind.OutOfScope, Key("out-of-scope", now), "not_a_software_change"));
        if (Start.Synthetic) return Close(CaseStateName.Observed, "synthetic:stop_after_triage", now);
        if (Data.Autonomy == AutonomyLevel.L0)
        {
            return Set(d => d with { Mode = InvestigationMode.Shadow })
                .EnterRun(CaseStateName.Investigating, newAttempt: true, "first", trigger, now)
                .Emit(new CaseAction(CaseActionKind.PostCard, "shadow-ack") { CardType = CardTypes.ShadowAck, Channel = Start.Channel },
                    new CaseAction(CaseActionKind.PostCard, "shadow") { CardType = CardTypes.Shadow, Channel = Data.Routing?.ShadowChannel });
        }
        InvestigationMode mode = Data.Kind == CaseKind.Feature ? InvestigationMode.Feature : InvestigationMode.Bug;
        CaseState next = Set(d => d with { Mode = mode })
            .EnterRun(CaseStateName.Investigating, newAttempt: true, "first", trigger, now)
            .Emit(new CaseAction(CaseActionKind.CreateJira, "jira-create"));
        if (Data.SecuritySensitive)
            next = next.Emit(new CaseAction(CaseActionKind.PostCard, "routed-to-security") { CardType = CardTypes.RoutedToSecurity, Channel = Start.Channel });
        return next;
    }

    private CaseState OnInvestigation(InvestigationOutcome o, DateTimeOffset now)
    {
        CaseState s = Spend(o.SpentUsd)
            .Remember(o.RepoMapRef, o.ReportRef, o.ValidationRef, o.ReproPatchRef, o.ReproResultRef, o.DiagnosisRef)
            .Set(d => d with { Repo = o.Repo ?? d.Repo });
        if (o.Mode == InvestigationMode.Shadow || Data.Mode == InvestigationMode.Shadow)
        {
            return s.Close(CaseStateName.Observed, $"shadow:{o.Kind}", now)
                .Emit(new CaseAction(CaseActionKind.PostCard, "shadow-output") { CardType = CardTypes.Shadow, Channel = Data.Routing?.ShadowChannel });
        }
        switch (o.Kind)
        {
            case InvestigationOutcomeKind.Diagnosed or InvestigationOutcomeKind.ImpactAnalyzed:
                return s.Set(d => d with { GuidanceRef = null }).EnterRun(CaseStateName.Planning, newAttempt: true, "first", $"outcome:{o.Kind}", now);
            case InvestigationOutcomeKind.NotLocalized or InvestigationOutcomeKind.BudgetExhausted:
                if (Data.InvestigationRetries >= CaseLimits.InvestigationRetries)
                    return s.Escalate(o.Kind == InvestigationOutcomeKind.NotLocalized ? "not_localized" : "investigation_budget_exhausted", now);
                return s.Set(d => d with { InvestigationRetries = d.InvestigationRetries + 1 })
                    .EnterRun(CaseStateName.Investigating, newAttempt: true, "retry", $"outcome:{o.Kind}", now);
            case InvestigationOutcomeKind.Refused:
                return s.Escalate("investigation_refused", now);
            case InvestigationOutcomeKind.InjectionSuspected:
                return s.InjectionSuspected(now);
            default:
                return s.IncompleteRerun(now);
        }
    }

    /// <summary>SEC consulted; tier +1 for any re-plan; counts toward the per-repo K2 trip (Section 4.4).</summary>
    private CaseState InjectionSuspected(DateTimeOffset now) => Set(d => d with { InjectionFlagged = true })
        .Emit(new CaseAction(CaseActionKind.Guardrail, Key("injection-suspected", now)) { Guardrail = GuardrailEventType.InjectionSuspected })
        .Escalate("injection_suspected", now);

    private CaseState OnPlanning(PlanningOutcome o, DateTimeOffset now)
    {
        CaseState s = Spend(o.SpentUsd).Remember(o.ProposalRef, o.OptionsRef, o.CritiqueRef, o.Risk?.Ref)
            .Set(d => d with { PlanVersion = Math.Max(d.PlanVersion, o.PlanVersion) });
        switch (o.Kind)
        {
            case PlanningOutcomeKind.ProposalReady:
                RiskTier tier = o.Risk?.Tier ?? RiskTier.Medium;
                decimal tierCap = o.Risk?.CaseCapUsd ?? 0;
                s = s.Set(d => d with
                {
                    PlanSha256 = o.PlanSha256,
                    Tier = tier,
                    Risk = o.Risk,
                    ScopePaths = o.ScopePaths,
                    NewFiles = o.NewFiles,
                    PlannedDependencies = o.PlannedDependencies,
                    EstimateUsd = o.EstimateUsd,
                    RecommendedOptionId = o.RecommendedOptionId,
                    ApprovalValidity = o.Risk?.ApprovalValidity ?? TimeSpan.Zero,
                    TierCapUsd = tierCap,
                    CaseCapUsd = Math.Max(d.CaseCapUsd, tierCap),
                    ApprovedAt = null,
                    ApproverOids = [],
                    GuidanceRef = null,
                });
                if (tierCap > Data.CaseCapUsd)
                {
                    s = s.Emit(new CaseAction(CaseActionKind.AdjustBudget, $"tier-cap:v{o.PlanVersion}")
                        { NewCapUsd = tierCap, BudgetReason = BudgetAdjustmentReason.TierAssigned });
                }
                if (Data.Autonomy == AutonomyLevel.L1 || tier == RiskTier.Restricted)
                {
                    return s.Close(CaseStateName.ProposalOnly, $"proposal:{(tier == RiskTier.Restricted ? "restricted" : "autonomy_l1")}", now,
                        ThreadMessageKind.ProposalOnly);
                }
                return s.Go(CaseStateName.AwaitingApproval, "outcome:ProposalReady", now)
                    .Emit(new CaseAction(CaseActionKind.CommentJira, $"jira-proposal:v{o.PlanVersion}") { JiraComment = JiraCommentKind.ProposalPosted });
            case PlanningOutcomeKind.BlockingCritique:
                return s.Escalate("blocking_critique", now);
            case PlanningOutcomeKind.Refused:
                return s.Escalate("planning_refused", now);
            case PlanningOutcomeKind.DlpBlocked:
                return s.Park(ParkReason.DlpBlocked, ErrorTypes.DlpBlocked, now);
            default:
                return s.IncompleteRerun(now);
        }
    }

    private CaseState OnImplementation(ImplOutcome o, DateTimeOffset now)
    {
        bool revising = Name == CaseStateName.Revising;
        CaseState s = Spend(o.SpentUsd).Remember(o.ChangesetRef, o.ResultRef);
        switch (o.Kind)
        {
            case ImplOutcomeKind.Done:
                s = s.Set(d => d with { Counters = d.Counters with { ConsecutiveBudgetStops = 0 } });
                if (revising)
                    return s.Set(d => d with { RevisionStep = PhaseKind.Verify }).EnterRun(CaseStateName.Revising, newAttempt: true, "revision", "outcome:Done", now);
                return s.EnterRun(CaseStateName.Verifying, newAttempt: true, "first", "outcome:Done", now);
            case ImplOutcomeKind.ScopeChangeRequested:
                return s.RequestScope(o.RequestedScopePaths, o.ScopeChangeReasonCode ?? "scope_change_requested", null, now);
            case ImplOutcomeKind.BudgetExhausted:
                int stops = Data.Counters.ConsecutiveBudgetStops + 1;
                s = s.Set(d => d with
                {
                    Counters = d.Counters with { ConsecutiveBudgetStops = stops },
                    Feedback = o.HandoffNotesRef is { } notes ? [notes] : [],
                });
                if (stops >= CaseLimits.ConsecutiveBudgetStops) return s.StopImplementation("implementation_budget_exhausted", now);
                return s.NextImplementAttempt("budget_stop", "outcome:BudgetExhausted", now);
            case ImplOutcomeKind.Blocked:
                return s.StopImplementation("implementation_blocked", now);
            case ImplOutcomeKind.Refused:
                return s.StopImplementation("implementation_refused", now);
            case ImplOutcomeKind.InjectionSuspected:
                return s.InjectionSuspected(now);
            default:
                return s.IncompleteRerun(now);
        }
    }

    /// <summary>The next implement attempt at the next effort, or escalation when the bound is reached (Section 4.5).</summary>
    private CaseState NextImplementAttempt(string reason, string trigger, DateTimeOffset now)
    {
        if (Data.BoundAttempts >= MaxImplementAttempts) return StopImplementation("attempts_exhausted", now);
        CaseStateName target = Name == CaseStateName.Revising ? CaseStateName.Revising : CaseStateName.Implementing;
        return Set(d => d with { RevisionStep = target == CaseStateName.Revising ? PhaseKind.Implement : d.RevisionStep })
            .EnterRun(target, newAttempt: true, reason, trigger, now);
    }

    /// <summary>Implementation cannot continue: Escalated, or for a revision round, back to InReview (Section 4.4).</summary>
    private CaseState StopImplementation(string reason, DateTimeOffset now)
    {
        if (Name != CaseStateName.Revising) return Escalate(reason, now);
        return Set(d => d with { RevisionStep = null })
            .Go(CaseStateName.InReview, $"revision_abandoned:{reason}", now)
            .Emit(CaseAction.Thread(ThreadMessageKind.RevisionAbandoned, Key("revision-abandoned", now), reason));
    }

    /// <summary>Opens a ScopeChange gate (at most 2 per case) that shows only the delta (Section 4.4).</summary>
    private CaseState RequestScope(IReadOnlyList<string> paths, string reason, RiskTier? recomputed, DateTimeOffset now, CaseStateName? resumeTo = null)
    {
        if (Data.Counters.ScopeChanges >= CaseLimits.ScopeChanges) return StopImplementation("scope_changes_exhausted", now);
        CaseStateName target = resumeTo ?? (Name == CaseStateName.Revising ? CaseStateName.Revising : CaseStateName.Implementing);
        return Set(d => d with
            {
                Counters = d.Counters with { ScopeChanges = d.Counters.ScopeChanges + 1 },
                RequestedScopePaths = paths,
                ScopeChangeReason = reason,
                RecomputedTier = recomputed,
                ResumeTo = target,
                RevisionStep = target == CaseStateName.Revising ? PhaseKind.Implement : d.RevisionStep,
            })
            .Go(CaseStateName.AwaitingScopeApproval, $"scope:{reason}", now);
    }

    private CaseState OnVerification(VerifyOutcome o, DateTimeOffset now)
    {
        bool revising = Name == CaseStateName.Revising;
        CaseState s = Spend(o.SpentUsd).Remember(o.ReportRef, o.FindingsRef);
        switch (o.Kind)
        {
            case VerifyOutcomeKind.Pass:
                s = s.Set(d => d with { Feedback = [] });
                if (revising)
                    return s.Set(d => d with { RevisionStep = PhaseKind.Publish }).EnterRun(CaseStateName.Revising, newAttempt: true, "revision", "outcome:Pass", now);
                return s.EnterRun(CaseStateName.Publishing, newAttempt: true, "first", "outcome:Pass", now);
            case VerifyOutcomeKind.Fail:
                s = s.Set(d => d with { Feedback = new[] { o.ReportRef, o.FindingsRef }.OfType<ArtifactRef>().ToList() });
                if (revising) s = s.Set(d => d with { RevisionStep = PhaseKind.Implement });
                return s.NextImplementAttempt("verify_failed", "outcome:Fail", now);
            case VerifyOutcomeKind.ScopeViolation:
                return s.RequestScope(o.OutOfScopePaths, "scope_violation", o.RecomputedTier, now);
            default:
                return s.IncompleteRerun(now);
        }
    }

    private CaseState OnPublish(PrPublication o, DateTimeOffset now)
    {
        CaseState s = Spend(o.SpentUsd).Remember(o.PublicationRef, o.NarrativeRef);
        switch (o.Kind)
        {
            case PublishOutcomeKind.Opened or PublishOutcomeKind.Updated:
                // A PR recorded by a held publication (Pause or Cancel pending) has no PrOpenedAt yet: this one announces it.
                bool opened = Data.Pr is null || o.Supersedes is not null || Data.PrOpenedAt is null;
                s = s.Set(d => d with
                {
                    Pr = o.Pr ?? d.Pr,
                    PrHeadSha = o.HeadSha ?? d.PrHeadSha,
                    PrOpenedAt = opened ? now : d.PrOpenedAt,
                    LastPrActivityAt = now,
                    HasSoftClaim = true,
                    RevisionStep = null,
                    PrNudgesSent = opened ? 0 : d.PrNudgesSent,
                    PendingMessages = d.PendingMessages,
                })
                .Go(CaseStateName.InReview, $"outcome:{o.Kind}", now);
                if (!opened) return s;
                return s.Emit(
                    CaseAction.Thread(ThreadMessageKind.PrOpened, $"pr-opened:{o.Pr?.Number}"),
                    new CaseAction(CaseActionKind.TransitionJira, "jira-in-review") { JiraTarget = Contracts.Activities.JiraTarget.InReview },
                    new CaseAction(CaseActionKind.CommentJira, $"jira-pr-opened:{o.Pr?.Number}") { JiraComment = JiraCommentKind.PrOpened });
            case PublishOutcomeKind.HeadMismatch or PublishOutcomeKind.BaseConflict:
                if (Data.Counters.HeadMismatches >= CaseLimits.HeadMismatches) return s.Escalate("head_mismatch", now);
                CaseStateName target = Name == CaseStateName.Revising ? CaseStateName.Revising : CaseStateName.Implementing;
                // Re-implement on a new RepoPin at the current head; never force-push. Not counted toward the attempt bound.
                return s.Set(d => d with
                    {
                        Counters = d.Counters with { HeadMismatches = d.Counters.HeadMismatches + 1 },
                        RepinOnly = true,
                        RevisionStep = target == CaseStateName.Revising ? PhaseKind.Implement : d.RevisionStep,
                    })
                    .EnterRun(target, newAttempt: true, "head_mismatch", $"outcome:{o.Kind}", now, countsTowardBound: false)
                    .Set(d => d with { NeedsDriftCheck = d.Repo is not null, DriftCheckFor = target });
            case PublishOutcomeKind.DlpBlocked:
                return s.Park(ParkReason.DlpBlocked, ErrorTypes.DlpBlocked, now);
            default:
                return s.IncompleteRerun(now);
        }
    }
}
