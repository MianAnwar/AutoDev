using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Phases;
using AutoDev.Workflows.Tests.Support;
using static AutoDev.Workflows.Tests.Support.States;

namespace AutoDev.Workflows.Tests.Unit;

/// <summary>Every row of the spec Section 4.4 transition table, the Section 4.5 bounds and the overlays, on the pure function.</summary>
public sealed class CaseStateTransitionTests
{
    [Fact]
    public void Received_posts_the_card_and_starts_intake_a1()
    {
        CaseState s = Triaging();
        Assert.Equal(CaseStateName.Triaging, s.Name);
        Assert.Equal("a1", s.AttemptLabel(PhaseKind.Intake));
        Assert.Equal("case/AD-2026-004211/intake/a1", s.PhaseInput(PhaseKind.Intake).WorkflowId());
    }

    [Theory]
    [InlineData(CaseKind.Bug, InvestigationMode.Bug)]
    [InlineData(CaseKind.Feature, InvestigationMode.Feature)]
    public void Ready_starts_investigation_in_the_matching_mode_and_links_Jira(CaseKind kind, InvestigationMode mode)
    {
        CaseState s = Triaging().Apply(Ready(kind), T0);
        Assert.Equal(CaseStateName.Investigating, s.Name);
        Assert.Equal(mode, s.Data.Mode);
        Assert.Contains(CaseActionKind.CreateJira, s.Actions());
    }

    [Fact]
    public void Ready_at_L0_investigates_in_shadow_with_one_acknowledgement_and_no_Jira()
    {
        CaseState s = Triaging().Apply(Ready(autonomy: AutonomyLevel.L0), T0);
        Assert.Equal(InvestigationMode.Shadow, s.Data.Mode);
        Assert.DoesNotContain(CaseActionKind.CreateJira, s.Actions());
        Assert.Equal([CardTypes.ShadowAck, CardTypes.Shadow], s.Outbox.Where(a => a.Kind == CaseActionKind.PostCard).Select(a => a.CardType));
    }

    [Theory]
    [InlineData(CaseKind.Question)]
    [InlineData(CaseKind.Other)]
    public void Questions_and_other_requests_are_out_of_scope(CaseKind kind) =>
        Assert.Equal(CaseStateName.OutOfScope, Triaging().Apply(Ready(kind), T0).Name);

    [Fact]
    public void Out_of_scope_routing_closes_the_case_with_the_reason()
    {
        CaseState s = Triaging().Apply(Ready() with { Routing = TestData.Routing(inScope: false) }, T0);
        Assert.Equal(CaseStateName.OutOfScope, s.Name);
        Assert.Contains(s.Outbox, a => a.Message == ThreadMessageKind.OutOfScope && a.ReasonCode == "repo_not_allowlisted");
        Assert.Equal(CaseStateName.OutOfScope, Triaging().Apply(IntakeOutcome.OutOfScope("divested_lob"), T0).Name);
    }

    [Fact]
    public void A_message_the_screen_withheld_escalates_to_the_triage_owner_instead_of_closing()
    {
        CaseState s = Triaging().Apply(IntakeOutcome.OutOfScope(IntakeWorkflow.ScreenWithheldReason) with { InjectionFlagged = true }, T0);
        Assert.Equal(CaseStateName.Escalated, s.Name);
        Assert.Equal(CaseStateName.Triaging, s.Data.EscalatedFrom);
        Assert.Equal(IntakeWorkflow.ScreenWithheldReason, s.Data.EscalationReason);
        Assert.True(s.Data.InjectionFlagged);
        Assert.Contains(s.Outbox, a => a.Message == ThreadMessageKind.Escalated && a.ReasonCode == IntakeWorkflow.ScreenWithheldReason);
        Assert.DoesNotContain(s.Outbox, a => a.Message == ThreadMessageKind.OutOfScope);
    }

    [Fact]
    public void Synthetic_probes_stop_after_triage()
    {
        CaseState s = Received(synthetic: true).Apply(new CaseCardPosted(null), T0).Apply(Ready(), T0);
        Assert.Equal(CaseStateName.Observed, s.Name);
        Assert.DoesNotContain(CaseActionKind.StartLearning, s.Actions());
    }

    [Fact]
    public void Clarification_runs_at_most_three_rounds_then_escalates_to_the_triage_owner()
    {
        CaseState s = Triaging();
        for (int round = 1; round <= CaseLimits.ClarificationRounds; round++)
        {
            s = s.Apply(IntakeOutcome.NeedsClarification(TestData.Ref("intake.questions", $"q{round}")), T0);
            Assert.Equal(CaseStateName.AwaitingClarification, s.Name);
            Assert.Equal(round, s.Data.Counters.ClarificationRounds);
            InboxRef answer = TestData.Inbox($"answer{round}", T0);
            s = s.Apply(Gate(GateKind.Clarification, GateStatus.Answered, GateDecision.Answer(answer, T0)), T0);
            Assert.Equal(CaseStateName.Triaging, s.Name);
            Assert.Equal($"a{round + 1}", s.AttemptLabel(PhaseKind.Intake));
            Assert.Contains(answer, s.Data.IntakeMessages);
        }
        s = s.Apply(IntakeOutcome.NeedsClarification(TestData.Ref("intake.questions", "q4")), T0);
        Assert.Equal(CaseStateName.Escalated, s.Name);
        Assert.Equal("clarification_rounds_exhausted", s.Data.EscalationReason);
    }

    [Fact]
    public void Unanswered_clarification_goes_Stale_with_a_closing_note()
    {
        CaseState s = Triaging().Apply(IntakeOutcome.NeedsClarification(TestData.Ref("intake.questions", "q")), T0)
            .Apply(Gate(GateKind.Clarification, GateStatus.Expired), T0);
        Assert.Equal(CaseStateName.Stale, s.Name);
        Assert.Contains(s.Outbox, a => a.Message == ThreadMessageKind.StaleClosing);
    }

    [Theory]
    [InlineData(0.95, CaseStateName.AwaitingDuplicateConfirmation)]
    [InlineData(0.5, CaseStateName.Investigating)]
    public void Duplicates_need_confidence_at_least_0_9(double confidence, CaseStateName expected)
    {
        IntakeOutcome duplicate = Ready() with { Kind = IntakeOutcomeKind.Duplicate, DuplicateOf = "AD-2026-004100", DuplicateConfidence = confidence };
        Assert.Equal(expected, Triaging().Apply(duplicate, T0).Name);
    }

    [Theory]
    [InlineData(GateStatus.Decided, DecisionKind.ConfirmDuplicate, CaseStateName.Duplicate)]
    [InlineData(GateStatus.Decided, DecisionKind.NotDuplicate, CaseStateName.Investigating)]
    [InlineData(GateStatus.Expired, DecisionKind.Answer, CaseStateName.Investigating)]
    public void Duplicate_confirmation_closes_or_continues_as_a_distinct_case(GateStatus status, DecisionKind decision, CaseStateName expected)
    {
        IntakeOutcome duplicate = Ready() with { Kind = IntakeOutcomeKind.Duplicate, DuplicateOf = "AD-2026-004100", DuplicateConfidence = 0.95 };
        GateDecision[] decisions = status == GateStatus.Decided ? [Decision(decision, TestData.Requester)] : [];
        CaseState s = Triaging().Apply(duplicate, T0).Apply(Gate(GateKind.DuplicateConfirmation, status, decisions), T0);
        Assert.Equal(expected, s.Name);
    }

    [Fact]
    public void Diagnosis_starts_planning_v1()
    {
        CaseState s = Planning();
        Assert.Equal(CaseStateName.Planning, s.Name);
        Assert.Equal("v1", s.AttemptLabel(PhaseKind.Plan));
        Assert.Equal(TestData.Pin(T0), s.Data.Repo);
        Assert.Equal(12m, s.Data.SpentUsd);
    }

    [Fact]
    public void Shadow_investigation_ends_Observed_and_starts_learning()
    {
        CaseState s = Investigating(autonomy: AutonomyLevel.L0).Apply(Diagnosed() with { Mode = InvestigationMode.Shadow }, T0);
        Assert.Equal(CaseStateName.Observed, s.Name);
        Assert.Contains(CaseActionKind.StartLearning, s.Actions());
    }

    [Theory]
    [InlineData(InvestigationOutcomeKind.NotLocalized, "not_localized")]
    [InlineData(InvestigationOutcomeKind.BudgetExhausted, "investigation_budget_exhausted")]
    public void Investigation_reruns_once_then_escalates(InvestigationOutcomeKind kind, string reason)
    {
        InvestigationOutcome stop = new() { Kind = kind, Mode = InvestigationMode.Bug };
        CaseState once = Investigating().Apply(stop, T0);
        Assert.Equal(CaseStateName.Investigating, once.Name);
        Assert.Equal("a2", once.AttemptLabel(PhaseKind.Investigate));
        CaseState twice = once.Apply(stop, T0);
        Assert.Equal(CaseStateName.Escalated, twice.Name);
        Assert.Equal(reason, twice.Data.EscalationReason);
        Assert.Equal(CaseStateName.Escalated, Investigating().Apply(stop with { Kind = InvestigationOutcomeKind.Refused }, T0).Name);
    }

    [Fact]
    public void Injection_suspected_escalates_flags_the_case_and_counts_toward_K2()
    {
        foreach (CaseState s in new[]
        {
            Investigating().Apply(new InvestigationOutcome { Kind = InvestigationOutcomeKind.InjectionSuspected, Mode = InvestigationMode.Bug }, T0),
            Implementing().Apply(Impl(ImplOutcomeKind.InjectionSuspected), T0),
        })
        {
            Assert.Equal(CaseStateName.Escalated, s.Name);
            Assert.True(s.Data.InjectionFlagged);
            Assert.Contains(s.Outbox, a => a.Guardrail == GuardrailEventType.InjectionSuspected);
        }
    }

    [Fact]
    public void Projected_spend_over_the_cap_waits_for_a_budget_extension_then_resumes()
    {
        CaseState implementing = Implementing().Apply(new DriftResult(false, "7c1e9a4", []), T0);
        CaseState overCap = implementing with { Data = implementing.Data with { SpentUsd = 35 } };
        BudgetWaitRequired wait = Assert.IsType<BudgetWaitRequired>(overCap.ProjectedOverCap());
        CaseState waiting = overCap.Apply(wait, T0);
        Assert.Equal(CaseStateName.AwaitingBudgetApproval, waiting.Name);
        Assert.Equal(CaseStateName.Implementing, waiting.Data.ResumeTo);

        CaseState approved = waiting.WithoutLease().Apply(Gate(GateKind.BudgetExtension, GateStatus.Approved, Decision(DecisionKind.Approve, TestData.Owner, null, 60)), T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, approved.Name);
        Assert.Equal(CaseStateName.Implementing, approved.Data.LeaseTarget);
        Assert.Equal(60m, approved.Data.CaseCapUsd);
        Assert.Contains(approved.Outbox, a => a.Kind == CaseActionKind.AdjustBudget && a.NewCapUsd == 60 && a.BudgetReason == BudgetAdjustmentReason.ExtensionApproved);
        Assert.Equal("a1.r1", approved.AttemptLabel(PhaseKind.Implement));         // the interrupted phase re-runs from its inputs
        Assert.Equal(CaseStateName.Escalated, waiting.Apply(Gate(GateKind.BudgetExtension, GateStatus.Rejected, Decision(DecisionKind.Reject, TestData.Owner)), T0).Name);
        Assert.Equal(CaseStateName.Escalated, waiting.Apply(Gate(GateKind.BudgetExtension, GateStatus.Expired), T0).Name);
    }

    [Theory]
    [InlineData(AutonomyLevel.L2, RiskTier.Medium, CaseStateName.AwaitingApproval)]
    [InlineData(AutonomyLevel.L1, RiskTier.Medium, CaseStateName.ProposalOnly)]
    [InlineData(AutonomyLevel.L2, RiskTier.Restricted, CaseStateName.ProposalOnly)]
    public void A_ready_proposal_opens_approval_unless_L1_or_Restricted(AutonomyLevel autonomy, RiskTier tier, CaseStateName expected)
    {
        CaseState s = Investigating(autonomy: autonomy).Apply(Diagnosed(), T0).Apply(Proposal(tier), T0);
        Assert.Equal(expected, s.Name);
        Assert.Equal(40m, s.Data.CaseCapUsd);
        Assert.Contains(s.Outbox, a => a.BudgetReason == BudgetAdjustmentReason.TierAssigned);
    }

    [Theory]
    [InlineData(PlanningOutcomeKind.BlockingCritique, CaseStateName.Escalated)]
    [InlineData(PlanningOutcomeKind.Refused, CaseStateName.Escalated)]
    [InlineData(PlanningOutcomeKind.DlpBlocked, CaseStateName.Parked)]
    public void Planning_failures_escalate_or_park(PlanningOutcomeKind kind, CaseStateName expected)
    {
        CaseState s = Planning().Apply(new PlanningOutcome { Kind = kind, PlanVersion = 1 }, T0);
        Assert.Equal(expected, s.Name);
        if (kind == PlanningOutcomeKind.DlpBlocked) Assert.Contains(s.Outbox, a => a.Ticket == PrivacyTicketKind.DlpBlocked);
    }

    [Fact]
    public void Approval_waits_for_a_lease_after_a_drift_check()
    {
        CaseState s = AwaitingApproval().Apply(Gate(GateKind.PlanApproval, GateStatus.Approved, Decision(DecisionKind.Approve)), T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, s.Name);
        Assert.True(s.Data.NeedsDriftCheck);
        Assert.Equal(CaseStateName.Implementing, s.Data.LeaseTarget);
        Assert.Equal([TestData.Approver], s.Data.ApproverOids);
        Assert.Equal("A", s.Data.ApprovedOptionId);
        Assert.Equal("a1", s.AttemptLabel(PhaseKind.Implement));
    }

    [Fact]
    public void Request_changes_replans_up_to_three_times_then_escalates()
    {
        CaseState s = AwaitingApproval();
        for (int round = 1; round <= CaseLimits.ChangeRequests; round++)
        {
            s = s.Apply(Gate(GateKind.PlanApproval, GateStatus.ChangesRequested, Decision(DecisionKind.RequestChanges)) with
            {
                CommentRef = TestData.Ref("intake.redacted", $"comment{round}"),
            }, T0);
            Assert.Equal(CaseStateName.Planning, s.Name);
            Assert.Equal($"v{round + 1}", s.AttemptLabel(PhaseKind.Plan));
            Assert.Contains(s.PhaseInput(PhaseKind.Plan).Inputs, a => a.Id == $"art_comment{round}");
            s = s.Apply(Proposal(version: round + 1), T0);
        }
        Assert.Equal(CaseStateName.Escalated, s.Apply(Gate(GateKind.PlanApproval, GateStatus.ChangesRequested, Decision(DecisionKind.RequestChanges)), T0).Name);
    }

    [Theory]
    [InlineData(GateStatus.Rejected, DecisionKind.Reject, CaseStateName.Rejected)]
    [InlineData(GateStatus.Decided, DecisionKind.DeclineImplementation, CaseStateName.ProposalOnly)]
    [InlineData(GateStatus.Expired, DecisionKind.Answer, CaseStateName.Stale)]
    public void Approval_outcomes_close_the_case(GateStatus status, DecisionKind decision, CaseStateName expected)
    {
        GateDecision[] decisions = status == GateStatus.Expired ? [] : [Decision(decision)];
        CaseState s = AwaitingApproval().Apply(Gate(GateKind.PlanApproval, status, decisions), T0);
        Assert.Equal(expected, s.Name);
        if (expected == CaseStateName.Rejected) Assert.Contains(s.Outbox, a => a.JiraTarget == JiraTarget.WontDo);
    }

    [Fact]
    public void Base_drift_on_scoped_files_replans_from_the_new_pin()
    {
        RepoPin newPin = TestData.Pin(T0, "9f03c6e");
        CaseState fromGate = AwaitingApproval().Apply(Gate(GateKind.PlanApproval, GateStatus.Withdrawn) with { WithdrawnForDrift = true, DriftPin = newPin }, T0);
        Assert.Equal(CaseStateName.Planning, fromGate.Name);
        Assert.Equal(newPin, fromGate.Data.Repo);
        Assert.Equal("v2", fromGate.AttemptLabel(PhaseKind.Plan));

        CaseState afterApproval = AwaitingApproval().Apply(Gate(GateKind.PlanApproval, GateStatus.Approved, Decision(DecisionKind.Approve)), T0)
            .Apply(new DriftResult(true, "9f03c6e", [TestData.Scope[0]], newPin), T0);
        Assert.Equal(CaseStateName.Planning, afterApproval.Name);
        Assert.Null(afterApproval.Data.ApprovedAt);
    }

    [Fact]
    public void A_granted_lease_starts_implementation_after_a_drift_check_and_24_h_in_the_queue_escalates()
    {
        CaseState granted = AwaitingRepoLease().WithLeaseRequested($"{CaseId}:1", T0).WithLease(Lease()).Apply(LeaseWait.Granted, T0);
        Assert.Equal(CaseStateName.Implementing, granted.Name);
        Assert.True(granted.Data.NeedsDriftCheck);

        CaseState queued = AwaitingRepoLease().WithLeaseRequested($"{CaseId}:1", T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, queued.Apply(LeaseWait.TimerDue, T0.AddHours(23)).Name);
        Assert.Equal(CaseStateName.Escalated, queued.Apply(LeaseWait.TimerDue, T0.AddHours(24)).Name);
    }

    [Fact]
    public void Done_verifies_and_pass_publishes()
    {
        Assert.Equal(CaseStateName.Verifying, Verifying().Name);
        Assert.Equal("a1", Verifying().AttemptLabel(PhaseKind.Verify));
        CaseState publishing = Verifying().Apply(Verify(VerifyOutcomeKind.Pass), T0);
        Assert.Equal(CaseStateName.Publishing, publishing.Name);
        Assert.True(publishing.Data.NeedsDriftCheck);
    }

    [Fact]
    public void Verification_failures_retry_at_higher_effort_up_to_three_attempts()
    {
        CaseState s = Verifying();
        for (int attempt = 2; attempt <= CaseLimits.ImplementAttempts; attempt++)
        {
            s = s.Apply(Verify(VerifyOutcomeKind.Fail), T0);
            Assert.Equal(CaseStateName.Implementing, s.Name);
            Assert.Equal(attempt, s.Data.BoundAttempts);
            Assert.Contains(s.PhaseInput(PhaseKind.Implement).Inputs, a => a.Type == "verify.report");
            s = s.Apply(Impl(ImplOutcomeKind.Done), T0);
        }
        Assert.Equal([Effort.Medium, Effort.High, Effort.XHigh], new[] { 1, 2, 3 }.Select(a => Contracts.Catalog.AgentCatalog.Get(AgentKind.Implementer).EffortForAttempt(a)));
        CaseState escalated = s.Apply(Verify(VerifyOutcomeKind.Fail), T0);
        Assert.Equal(CaseStateName.Escalated, escalated.Name);
        Assert.Equal(CaseStateName.Verifying, escalated.Data.EscalatedFrom);

        // The owner may grant 2 more attempts once, for escalations from Implementing or Verifying.
        // Entering Escalated released the lease (the workflow does that on entry).
        CaseState granted = escalated.WithoutLease().Apply(Gate(GateKind.Escalation, GateStatus.Decided, Decision(DecisionKind.GrantAttempts, TestData.Owner)), T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, granted.Name);
        Assert.Equal(CaseLimits.ImplementAttemptsAfterGrant, granted.MaxImplementAttempts);
        Assert.Equal("a4", granted.AttemptLabel(PhaseKind.Implement));
    }

    [Fact]
    public void Scope_change_requests_wait_for_a_delta_approval_at_most_twice()
    {
        CaseState s = Implementing().Apply(Impl(ImplOutcomeKind.ScopeChangeRequested), T0);
        Assert.Equal(CaseStateName.AwaitingScopeApproval, s.Name);
        Assert.Equal(["src/Timekeeping.Domain/Punches/PunchPairing.cs"], s.Data.RequestedScopePaths);

        CaseState approved = s.WithoutLease().Apply(Gate(GateKind.ScopeChange, GateStatus.Approved, Decision(DecisionKind.Approve)), T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, approved.Name);
        Assert.Contains("src/Timekeeping.Domain/Punches/PunchPairing.cs", approved.Data.ScopePaths);
        Assert.Equal("sha-delta", approved.Data.PlanSha256);
        Assert.Equal("a2", approved.AttemptLabel(PhaseKind.Implement));

        Assert.Equal(CaseStateName.Planning, s.Apply(Gate(GateKind.ScopeChange, GateStatus.Rejected, Decision(DecisionKind.Reject)), T0).Name);
        Assert.Equal(CaseStateName.Escalated, s.Apply(Gate(GateKind.ScopeChange, GateStatus.Expired), T0).Name);

        CaseState third = Implementing() with { Data = Implementing().Data with { Counters = new CaseCounters { ScopeChanges = 2 } } };
        Assert.Equal(CaseStateName.Escalated, third.Apply(Impl(ImplOutcomeKind.ScopeChangeRequested), T0).Name);
        Assert.Equal(CaseStateName.AwaitingScopeApproval, Verifying().Apply(Verify(VerifyOutcomeKind.ScopeViolation), T0).Name);
    }

    [Fact]
    public void Budget_stops_retry_once_at_the_next_effort_with_hand_off_notes_then_escalate()
    {
        CaseState once = Implementing().Apply(Impl(ImplOutcomeKind.BudgetExhausted), T0);
        Assert.Equal(CaseStateName.Implementing, once.Name);
        Assert.Equal("a2", once.AttemptLabel(PhaseKind.Implement));
        Assert.Equal(Effort.High, once.PhaseInput(PhaseKind.Implement).Budget.Effort);
        Assert.Contains(once.PhaseInput(PhaseKind.Implement).Inputs, a => a.Id == "art_notes");
        CaseState twice = once.Apply(Impl(ImplOutcomeKind.BudgetExhausted), T0);
        Assert.Equal(CaseStateName.Escalated, twice.Name);
        Assert.Equal("implementation_budget_exhausted", twice.Data.EscalationReason);
    }

    [Theory]
    [InlineData(ImplOutcomeKind.Blocked)]
    [InlineData(ImplOutcomeKind.Refused)]
    public void Blocked_or_refused_implementation_escalates(ImplOutcomeKind kind) =>
        Assert.Equal(CaseStateName.Escalated, Implementing().Apply(Impl(kind), T0).Name);

    [Fact]
    public void A_soft_deadline_reruns_the_phase_once_without_counting_an_attempt()
    {
        CaseState once = Implementing().Apply(Impl(ImplOutcomeKind.Incomplete), T0);
        Assert.Equal(CaseStateName.Implementing, once.Name);
        Assert.Equal("a1.r1", once.AttemptLabel(PhaseKind.Implement));
        Assert.Equal(1, once.Data.BoundAttempts);
        Assert.Equal(CaseStateName.Escalated, once.Apply(Impl(ImplOutcomeKind.Incomplete), T0).Name);
    }

    [Fact]
    public void An_opened_PR_is_the_point_of_no_return_into_InReview()
    {
        CaseState s = Publishing().Apply(Published(), T0);
        Assert.Equal(CaseStateName.InReview, s.Name);
        Assert.True(s.JustEntered(CaseStateName.InReview));
        Assert.True(s.Data.HasSoftClaim);
        Assert.Contains(s.Outbox, a => a.Message == ThreadMessageKind.PrOpened);
        Assert.Contains(s.Outbox, a => a.JiraTarget == JiraTarget.InReview);
    }

    [Fact]
    public void A_head_mismatch_reimplements_on_the_current_head_once_then_escalates()
    {
        CaseState once = Publishing().Apply(Published(PublishOutcomeKind.HeadMismatch), T0);
        Assert.Equal(CaseStateName.Implementing, once.Name);
        Assert.True(once.Data.RepinOnly);
        CaseState repinned = once.Apply(new DriftResult(true, "def456", [TestData.Scope[0]]), T0);
        Assert.Equal(CaseStateName.Implementing, repinned.Name);           // re-pinned, not re-planned
        Assert.Equal("def456", repinned.Data.Repo?.BaseSha);
        CaseState again = repinned.Apply(Impl(ImplOutcomeKind.Done), T0).Apply(Verify(VerifyOutcomeKind.Pass), T0).Apply(Published(PublishOutcomeKind.HeadMismatch), T0);
        Assert.Equal(CaseStateName.Escalated, again.Name);
    }

    [Fact]
    public void Flaky_CI_asks_the_owner_for_one_rerun_and_follows_up_after_4_business_hours()
    {
        CaseState s = InReview().Apply(new CiTriaged(Pr(PrLifecycle.Open, CiConclusion.Failure, 88213), 88213, CiTriageClass.Flaky, null), T0);
        Assert.Equal(CaseStateName.InReview, s.Name);
        Assert.Contains(s.Outbox, a => a.Kind == CaseActionKind.RequestCiRerun && a.RunId == 88213);
        DateTimeOffset due = BusinessCalendar.Standard().AddBusinessTime(T0, CaseLimits.CiRerunWait);
        Assert.DoesNotContain(s.WithActionsDone().Apply(new ReviewTimerDue(due.AddMinutes(-1)), due.AddMinutes(-1)).Outbox, a => a.Message == ThreadMessageKind.CiRerunOverdue);
        CaseState followUp = s.WithActionsDone().Apply(new ReviewTimerDue(due), due);
        Assert.Contains(followUp.Outbox, a => a.Message == ThreadMessageKind.CiRerunOverdue);
        Assert.False(s.NeedsCiTriage(Pr(PrLifecycle.Open, CiConclusion.Failure, 88213)));   // the same run is not triaged twice
    }

    [Fact]
    public void CI_caused_by_the_change_revises_at_most_twice()
    {
        CaseState s = InReview();
        for (int repair = 1; repair <= CaseLimits.CiRepairs; repair++)
        {
            s = s.Apply(new CiTriaged(Pr(PrLifecycle.Open, CiConclusion.Failure, repair), repair, CiTriageClass.CausedByChange, null), T0);
            Assert.Equal(CaseStateName.AwaitingRepoLease, s.Name);
            Assert.Equal(CaseStateName.Revising, s.Data.LeaseTarget);
            s = s.WithLeaseRequested($"{CaseId}:{repair + 1}", T0).WithLease(Lease(repair + 1)).Apply(LeaseWait.Granted, T0);
            Assert.Equal(CaseStateName.Revising, s.Name);
            s = s.Apply(Impl(ImplOutcomeKind.Done), T0).Apply(Verify(VerifyOutcomeKind.Pass), T0).Apply(Published(PublishOutcomeKind.Updated), T0).WithoutLease();
            Assert.Equal(CaseStateName.InReview, s.Name);
        }
        CaseState exhausted = s.Apply(new CiTriaged(Pr(PrLifecycle.Open, CiConclusion.Failure, 9), 9, CiTriageClass.CausedByChange, null), T0);
        Assert.Equal(CaseStateName.InReview, exhausted.Name);
        Assert.Contains(exhausted.Outbox, a => a.ReasonCode == "ci_repairs_exhausted");
    }

    [Fact]
    public void Revise_rounds_are_bounded_and_a_failed_round_leaves_the_PR_as_is()
    {
        RevisionIntake accepted = new(true, null, TestData.Ref("revision.request", "rev"), TestData.Scope, null);
        CaseState revising = InReview().Apply(accepted, T0).WithLeaseRequested($"{CaseId}:2", T0).WithLease(Lease(2)).Apply(LeaseWait.Granted, T0);
        Assert.Equal(CaseStateName.Revising, revising.Name);
        Assert.Equal(PhaseKind.Implement, revising.Data.RevisionStep);
        CaseState abandoned = revising.Apply(Impl(ImplOutcomeKind.Blocked), T0);
        Assert.Equal(CaseStateName.InReview, abandoned.Name);
        Assert.Contains(abandoned.Outbox, a => a.Message == ThreadMessageKind.RevisionAbandoned);

        CaseState exhausted = InReview() with { Data = InReview().Data with { Counters = new CaseCounters { RevisionRounds = 3 } } };
        Assert.Contains(exhausted.Apply(accepted, T0).Outbox, a => a.ReasonCode == "revision_rounds_exhausted");
        Assert.Equal(CaseStateName.AwaitingScopeApproval,
            InReview().Apply(new RevisionIntake(false, "out_of_scope", null, ["src/Other.cs"], null), T0).Name);
    }

    [Theory]
    [InlineData(PrLifecycle.Merged, CaseStateName.Completed, JiraTarget.Done)]
    [InlineData(PrLifecycle.Closed, CaseStateName.ClosedUnmerged, JiraTarget.Closed)]
    public void Merged_or_closed_PRs_end_the_case_drop_the_claim_and_start_learning(PrLifecycle pr, CaseStateName expected, JiraTarget jira)
    {
        CaseState s = InReview().Apply(Pr(pr), T0);
        Assert.Equal(expected, s.Name);
        Assert.Contains(CaseActionKind.DropSoftClaim, s.Actions());
        Assert.Contains(CaseActionKind.StartLearning, s.Actions());
        Assert.Contains(s.Outbox, a => a.JiraTarget == jira);
    }

    [Fact]
    public void Thirty_days_without_activity_abandons_the_case_and_labels_the_PR()
    {
        CaseState s = InReview().Apply(new ReviewTimerDue(T0.AddDays(30)), T0.AddDays(30));
        Assert.Equal(CaseStateName.Abandoned, s.Name);
        Assert.Contains(CaseActionKind.StopPr, s.Actions());
    }

    [Fact]
    public void PR_nudges_go_out_at_2_and_7_business_days()
    {
        CaseState s = InReview();
        DateTimeOffset second = BusinessCalendar.Standard().AddBusinessDays(T0, 2);
        CaseState nudged = s.Apply(new ReviewTimerDue(second), second);
        Assert.Contains(nudged.Outbox, a => a.Message == ThreadMessageKind.PrNudge);
        Assert.Equal(1, nudged.Data.PrNudgesSent);
        DateTimeOffset seventh = BusinessCalendar.Standard().AddBusinessDays(T0, 7);
        Assert.DoesNotContain(nudged.WithActionsDone().Apply(new ReviewTimerDue(seventh.AddHours(-1)), seventh.AddHours(-1)).Outbox, a => a.Message == ThreadMessageKind.PrNudge);
        Assert.Equal(2, nudged.WithActionsDone().Apply(new ReviewTimerDue(seventh), seventh).Data.PrNudgesSent);
    }

    [Theory]
    [InlineData(DecisionKind.RerunInvestigation, CaseStateName.Investigating)]
    [InlineData(DecisionKind.Replan, CaseStateName.Planning)]
    [InlineData(DecisionKind.TakeOver, CaseStateName.HandedOff)]
    [InlineData(DecisionKind.Close, CaseStateName.Abandoned)]
    public void Escalation_decisions_route_the_case(DecisionKind decision, CaseStateName expected)
    {
        CaseState escalated = Investigating().Apply(new InvestigationOutcome { Kind = InvestigationOutcomeKind.Refused, Mode = InvestigationMode.Bug }, T0);
        CaseState s = escalated.Apply(Gate(GateKind.Escalation, GateStatus.Decided, Decision(decision, TestData.Owner)), T0);
        Assert.Equal(expected, s.Name);
        Assert.Equal(CaseStateName.Abandoned, escalated.Apply(Gate(GateKind.Escalation, GateStatus.Expired), T0).Name);
    }

    [Fact]
    public void Take_over_or_close_after_the_PR_exists_comments_and_labels_it()
    {
        CaseState s = InReview().WithJira(new JiraLink("TK-2291", "https://jira.invalid/TK-2291", true))
            .WithTerminalRequest(CaseStateName.HandedOff, TestData.Owner).Apply(new PhaseInterrupted(InterruptReason.TakeOver), T0);
        Assert.Equal(CaseStateName.HandedOff, s.Name);
        Assert.Contains(CaseActionKind.StopPr, s.Actions());
        Assert.Contains(s.Outbox, a => a.Kind == CaseActionKind.AssignJira && a.AssigneeOid == TestData.Owner);
        CaseState cancelled = Implementing().WithTerminalRequest(CaseStateName.Cancelled, TestData.Requester).Apply(new PhaseInterrupted(InterruptReason.Cancel), T0);
        Assert.Equal(CaseStateName.Cancelled, cancelled.Name);
        Assert.DoesNotContain(CaseActionKind.StopPr, cancelled.Actions());
    }

    [Fact]
    public void Pause_overlays_any_active_state_and_resume_reruns_the_phase_via_a_new_lease()
    {
        PauseCommand pause = new("ks-1", PauseLevel.K2, KillSwitchScope.Global, "change_freeze", T0);
        CaseState paused = Implementing().WithPause(pause, T0);
        Assert.Equal(CaseStateName.Paused, paused.Name);
        Assert.Equal(CaseStateName.Implementing, paused.Data.PriorState);
        Assert.Equal(InterruptReason.Pause, paused.Interrupt);
        Assert.True(CaseStateName.Paused.ReleasesOnEntry());

        CaseState resumed = paused.Apply(new PhaseInterrupted(InterruptReason.Pause), T0).WithoutLease()
            .Resumed(new ResumeRequest([], pause.CommandId), T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, resumed.Name);
        Assert.Equal(CaseStateName.Implementing, resumed.Data.LeaseTarget);
        Assert.Equal("a1.r1", resumed.AttemptLabel(PhaseKind.Implement));       // not counted toward the attempt bound
        Assert.Null(resumed.Data.PauseLevel);

        Assert.Equal(CaseStateName.Implementing, Implementing().WithPause(pause with { Level = PauseLevel.K1 }, T0).Name);   // K1 only queues new cases
        Assert.Equal(CaseStateName.Implementing,
            Implementing().WithPause(pause with { Scope = new KillSwitchScope(KillSwitchScopeKind.Repo, "ssi/other") }, T0).Name);
    }

    [Theory]
    [InlineData(KillSwitchScopeKind.Global, "", true)]
    [InlineData(KillSwitchScopeKind.Tenant, TestData.Tenant, true)]
    [InlineData(KillSwitchScopeKind.Tenant, "other-tenant", false)]
    [InlineData(KillSwitchScopeKind.Repo, "Your-Org/Timekeeping-API", true)]          // GitHub names compare case-insensitively
    [InlineData(KillSwitchScopeKind.Repo, "ssi/shift-marketplace", false)]
    [InlineData(KillSwitchScopeKind.Channel, "C07TKBUGS", true)]
    [InlineData(KillSwitchScopeKind.Channel, "C0OTHER", false)]
    public void A_batch_pause_applies_only_when_its_scope_covers_the_case(KillSwitchScopeKind kind, string value, bool applies)
    {
        // G4 question 2: the kill-switch batch reaches every running case of the tenant; each case applies only the ones naming it.
        PauseCommand pause = new($"ks-{kind}", PauseLevel.K2, new KillSwitchScope(kind, value), "change_freeze", T0);
        Assert.Equal(applies ? CaseStateName.Paused : CaseStateName.Implementing, Implementing().WithPause(pause, T0).Name);
        Assert.Equal(applies, Implementing().PauseApplies(pause));
    }

    [Fact]
    public void A_case_scoped_channel_pause_names_the_thread()
    {
        CaseState s = Implementing();
        PauseCommand thread = new("ks-thread", PauseLevel.K2, new KillSwitchScope(KillSwitchScopeKind.Channel, s.ThreadKey), "case_hold", T0);
        Assert.Equal(CaseStateName.Paused, s.WithPause(thread, T0).Name);
    }

    [Fact]
    public void A_thread_reply_that_starts_a_case_is_handled_as_its_root()
    {
        // G4 question 3: the update-with-start message is the case's root whatever its kind. Intake reads it from the start
        // refs, so it is never queued a second time; later replies are ordinary pending messages.
        CaseState s = Triaging();
        InboundMessage startReply = TestData.Message(s.Start, s.Start.InboxRef, InboundMessageKind.ThreadReply, T0);
        Assert.True(s.IsStartMessage(startReply));
        Assert.Same(s, s.WithPendingMessage(startReply));
        Assert.Equal([s.Start.InboxRef], s.PhaseInput(PhaseKind.Intake).Params().InboxRefs);

        InboundMessage later = TestData.Message(s.Start, TestData.Inbox("Ev0009", T0), InboundMessageKind.ThreadReply, T0);
        Assert.False(s.IsStartMessage(later));
        Assert.True(s.WithPendingMessage(later).HasPendingMessage);
    }

    [Fact]
    public void Infrastructure_faults_park_with_the_reason_and_an_operator_rerun_resumes()
    {
        CaseState parked = Verifying().Apply(new InfrastructureFault(ErrorTypes.SpendLimit, ParkReason.SpendLimit), T0);
        Assert.Equal(CaseStateName.Parked, parked.Name);
        Assert.Equal(ParkReason.SpendLimit, parked.Data.ParkReason);
        Assert.Equal(CaseStateName.Verifying, parked.Data.PriorState);
        Assert.Contains(parked.Outbox, a => a.OpsNotice == OpsNoticeKind.Parked);
        Assert.Equal(BusinessCalendar.Standard().AddBusinessDays(T0, 1), parked.ParkedOverdueAt());

        RerunPhaseRequest rerun = new("token", PhaseKind.Implement, 1, RerunMode.Retry, "limit_raised");
        CaseState rerunning = parked.WithoutLease().Apply(new RerunRequested(rerun, null), T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, rerunning.Name);
        Assert.Equal("a1.r1", rerunning.AttemptLabel(PhaseKind.Implement));
        Assert.Null(rerunning.Data.ParkReason);
        Assert.Contains(rerunning.Outbox, a => a.Kind == CaseActionKind.Supersede && a.ArtifactIds.Contains("art_changeset-Done"));
    }

    [Fact]
    public void LlmUnavailable_parks_resume_automatically_in_a_jittered_batch()
    {
        CaseState parked = Planning().Apply(InfrastructureFault.From(new Temporalio.Exceptions.ApplicationFailureException("x", ErrorTypes.LlmUnavailable)), T0);
        Assert.Equal(ParkReason.LlmUnavailable, parked.Data.ParkReason);
        CaseState scheduled = parked.WithAutoResumeScheduled(T0, 3);
        Assert.False(scheduled.AutoResumeDue(T0.AddMinutes(14)));
        Assert.True(scheduled.AutoResumeDue(T0.AddMinutes(15)));
        CaseState resumed = scheduled.AutoResumed(T0.AddMinutes(15));
        Assert.Equal(CaseStateName.Planning, resumed.Name);
        Assert.Equal("v1.r1", resumed.AttemptLabel(PhaseKind.Plan));
    }

    [Fact]
    public void A_budget_exceeded_child_failure_is_a_budget_wait_not_a_park() =>
        Assert.Equal(CaseStateName.AwaitingBudgetApproval,
            Implementing().Apply(new InfrastructureFault(ErrorTypes.BudgetExceeded, ParkReason.InfrastructureFault), T0).Name);

    [Fact]
    public void Lease_lost_mid_implementation_reacquires_and_reruns_from_inputs()
    {
        CaseState lost = Implementing().WithLeaseLost($"{CaseId}:1");
        Assert.Equal(InterruptReason.LeaseLost, lost.Interrupt);
        CaseState next = lost.Apply(new PhaseInterrupted(InterruptReason.LeaseLost), T0);
        Assert.Equal(CaseStateName.AwaitingRepoLease, next.Name);
        Assert.Equal(CaseStateName.Implementing, next.Data.LeaseTarget);
        Assert.Equal("a1.r1", next.AttemptLabel(PhaseKind.Implement));
        Assert.Equal(InterruptReason.None, Implementing().WithLeaseLost("other:9").Interrupt);
    }

    [Fact]
    public void Snapshot_round_trips_and_upcasts()
    {
        CaseState s = InReview();
        CaseSnapshot snapshot = s.ToSnapshot();
        CaseState restored = CaseState.From(s.Start with { Snapshot = snapshot }, continued: true);
        Assert.Equal(s.Data with { TrustedKeys = null }, restored.Data);          // every run loads its own keys (SEC-1)
        Assert.False(restored.JustEntered(CaseStateName.InReview));             // no second continue-as-new right after the first
        Assert.Throws<NotSupportedException>(() => CaseState.From(s.Start with { Snapshot = snapshot with { SchemaVersion = 99 } }, continued: true));
        Assert.True(s.AtQuiescentBoundary);
    }

    [Fact]
    public void Status_is_metadata_only()
    {
        CaseStatus status = Implementing().ToStatus();
        Assert.Equal(CaseStateName.Implementing, status.State);
        Assert.True(status.LeaseHeld);
        Assert.Equal("a1", status.AttemptLabel);
        Assert.Equal(1, status.ImplementAttempt);
    }
}
