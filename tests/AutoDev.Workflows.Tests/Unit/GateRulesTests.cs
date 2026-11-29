using AutoDev.Contracts;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Gates;
using AutoDev.Workflows.Tests.Support;

namespace AutoDev.Workflows.Tests.Unit;

/// <summary>The <c>SubmitDecision</c>, <c>Withdraw</c> and <c>Reassign</c> validators and the quorum rule (spec Sections 4.6, 8.4, 8.5).</summary>
public sealed class GateRulesTests : IDisposable
{
    private static readonly DateTimeOffset Now = States.T0;
    private const string GateId = "case/AD-2026-004211/gate/1";
    private readonly TestKeys _keys = new();

    private GateSpec Spec(RiskTier tier = RiskTier.Medium, int quorum = 1, IReadOnlyList<RoleSlot>? slots = null, GateKind kind = GateKind.PlanApproval) => new()
    {
        GateId = GateId,
        CaseId = "AD-2026-004211",
        Tenant = TestData.Tenant,
        Kind = kind,
        PlanVersion = 1,
        PlanSha256 = "sha-v1",
        Nonce = "nonce-1",
        Tier = tier,
        Quorum = quorum,
        RequiredRoles = [ActorRole.PlanApprover, ActorRole.TechLead, ActorRole.ProductOwner, ActorRole.EngineeringManager],
        RoleSlots = slots ?? [],
        Eligible = new Dictionary<string, IReadOnlyList<ActorRole>>
        {
            [TestData.Approver] = [ActorRole.PlanApprover, ActorRole.TechLead],
            [TestData.ProductOwner] = [ActorRole.ProductOwner],
            [TestData.Requester] = [ActorRole.PlanApprover],
            [TestData.EngineeringManager] = [ActorRole.EngineeringManager],
            ["oid-no-role"] = [ActorRole.Reviewer],
        },
        AllowedDecisions = [DecisionKind.Approve, DecisionKind.Reject, DecisionKind.RequestChanges],
        RequesterOid = TestData.Requester,
        CaseOwnerOid = TestData.Owner,
        RequiresStepUp = tier == RiskTier.High,
        CodeownerOids = [TestData.Approver, TestData.BackupCodeowner],
        EngineeringManagerOids = [TestData.EngineeringManager],
        TrustedKeys = _keys.Trusted,
        Calendar = BusinessCalendar.Standard(),
        Channel = TestData.Channel,
        OpenedAt = Now,
        Budget = kind == GateKind.BudgetExtension ? new BudgetRequestInfo(35, 10, 20, 40, 40) : null,
    };

    /// <summary>A decision request whose token carries <c>dec</c> = <paramref name="tokenDecision"/>, by default the decision itself.</summary>
    private async Task<GateDecisionRequest> RequestAsync(string oid = TestData.Approver, DecisionKind decision = DecisionKind.Approve, string sha = "sha-v1",
        string nonce = "nonce-1", bool stepUp = true, EcdsaTokenSigner? signer = null, DateTimeOffset? issued = null, IdentitySource source = IdentitySource.Portal,
        string? cardMessageId = null, decimal? newCap = null, string action = ActorActions.GateDecide, DecisionKind? tokenDecision = null, bool noDec = false)
    {
        DecisionKind? dec = action == ActorActions.GateDecide && !noDec ? tokenDecision ?? decision : null;   // only gate.decide carries dec
        // The live token roles match the snapshot (SEC-3); gate.decide tokens carry the option they approve (SEC-2).
        IReadOnlyList<ActorRole> roles = Spec().Eligible.TryGetValue(oid, out IReadOnlyList<ActorRole>? snapshot) ? snapshot : [];
        string? option = action == ActorActions.GateDecide ? "A" : null;
        string token = await _keys.TokenAsync(oid, action, GateId, issued ?? Now, roles, nonce, source, stepUp, signer, TestData.Channel.Channel, cardMessageId, dec,
            option);
        // Step-up gates need a written reason (SEC-7).
        return new GateDecisionRequest(GateId, 1, sha, nonce, token, decision, "A", CommentRef: TestData.Inbox("reason", Now), NewCapUsd: newCap);
    }

    private static string? Check(GateSpec spec, GateDecisionRequest request, IReadOnlyList<GateDecision>? decisions = null, IReadOnlyList<CardCopy>? cards = null) =>
        GateRules.ValidateDecision(spec, GateStatus.Open, decisions ?? [], cards ?? [], request, Now);

    [Fact]
    public async Task A_valid_decision_passes() => Assert.Null(Check(Spec(), await RequestAsync()));

    [Fact]
    public async Task A_forged_token_is_rejected() =>
        Assert.Equal("token_badsignature", Check(Spec(), await RequestAsync(signer: _keys.Forger)));

    [Fact]
    public async Task An_expired_token_is_rejected() =>
        Assert.Equal("token_expired", Check(Spec(), await RequestAsync(issued: Now.AddMinutes(-6))));

    [Fact]
    public async Task A_token_for_another_action_is_rejected() =>
        Assert.Equal("token_wrongaction", Check(Spec(), await RequestAsync(action: ActorActions.GateWithdraw)));

    [Fact]
    public async Task A_click_cannot_be_resubmitted_as_another_decision()
    {
        // The signer bound the token to Reject (dec claim); swapping the request to Approve is rejected, and vice versa.
        Assert.Equal("token_wrongdecision", Check(Spec(), await RequestAsync(decision: DecisionKind.Approve, tokenDecision: DecisionKind.Reject)));
        Assert.Equal("token_wrongdecision", Check(Spec(), await RequestAsync(decision: DecisionKind.Reject, tokenDecision: DecisionKind.Approve)));
        Assert.Equal("token_wrongdecision", Check(Spec(), await RequestAsync(decision: DecisionKind.RequestChanges, tokenDecision: DecisionKind.Approve)));
        // A gate.decide token without dec binds no decision, so it authorizes none.
        Assert.Equal("token_wrongdecision", Check(Spec(), await RequestAsync(noDec: true)));
        Assert.Null(Check(Spec(), await RequestAsync(decision: DecisionKind.Reject)));
    }

    [Fact]
    public async Task A_portal_decision_needs_no_card_copy()
    {
        // G4 question 1: portal requests carry no card (Card == null); the portal shows the plan digest itself. Recorded chat
        // copies do not make a portal decision depend on them.
        GateDecisionRequest portal = await RequestAsync(source: IdentitySource.Portal);
        Assert.Null(portal.Card);
        Assert.Null(Check(Spec(), portal, cards: [new CardCopy(ChatPlatform.Slack, TestData.Channel.Channel, "ts-1")]));
        Assert.Null(Check(Spec() with { PortalOnly = true }, portal));
        // A chat click without a recorded copy is still refused.
        Assert.Equal("card_not_recorded", Check(Spec(), await RequestAsync(source: IdentitySource.Teams, cardMessageId: "act-9")));
    }

    [Fact]
    public async Task A_stale_digest_is_rejected() => Assert.Equal("stale_digest", Check(Spec(), await RequestAsync(sha: "sha-v0")));

    [Fact]
    public async Task A_stale_card_nonce_is_rejected() => Assert.Equal("stale_card", Check(Spec(), await RequestAsync(nonce: "nonce-0")));

    [Fact]
    public async Task An_actor_outside_the_snapshot_is_rejected() => Assert.Equal("not_eligible", Check(Spec(), await RequestAsync(oid: "oid-stranger")));

    [Fact]
    public async Task A_missing_required_role_is_rejected() => Assert.Equal("missing_role", Check(Spec(), await RequestAsync(oid: "oid-no-role")));

    [Fact]
    public async Task The_requester_cannot_approve() => Assert.Equal("requester_excluded", Check(Spec(), await RequestAsync(oid: TestData.Requester)));

    [Fact]
    public async Task A_second_vote_by_the_same_person_is_rejected()
    {
        GateDecisionRequest request = await RequestAsync();
        GateDecision first = new(VerifiedActorToken.Read(request.ActorToken), DecisionKind.Approve, "A", null, Now);
        Assert.Equal("already_decided", Check(Spec(quorum: 2), request, [first]));
    }

    [Fact]
    public async Task High_tier_requires_a_step_up_within_10_minutes()
    {
        Assert.Equal("step_up_required", Check(Spec(RiskTier.High), await RequestAsync(stepUp: false)));
        Assert.Null(Check(Spec(RiskTier.High), await RequestAsync(stepUp: true)));
    }

    [Fact]
    public async Task Chat_clicks_count_only_on_recorded_card_copies()
    {
        GateDecisionRequest forwarded = await RequestAsync(source: IdentitySource.Slack, cardMessageId: "ts-forwarded");
        Assert.Equal("card_not_recorded", Check(Spec(), forwarded, cards: [new CardCopy(ChatPlatform.Slack, TestData.Channel.Channel, "ts-1")]));
        GateDecisionRequest recorded = await RequestAsync(source: IdentitySource.Slack, cardMessageId: "ts-1");
        Assert.Null(Check(Spec(), recorded, cards: [new CardCopy(ChatPlatform.Slack, TestData.Channel.Channel, "ts-1")]));
    }

    [Fact]
    public async Task Closed_gates_and_disallowed_decisions_are_rejected()
    {
        GateDecisionRequest request = await RequestAsync();
        Assert.Equal("gate_closed", GateRules.ValidateDecision(Spec(), GateStatus.Approved, [], [], request, Now));
        Assert.Equal("decision_not_allowed", Check(Spec(), await RequestAsync(decision: DecisionKind.GrantAttempts)));
        Assert.Equal("portal_only", Check(Spec() with { PortalOnly = true }, await RequestAsync(source: IdentitySource.Slack, cardMessageId: "x")));
    }

    [Fact]
    public async Task Budget_extensions_above_twice_the_tier_cap_need_the_EM()
    {
        GateSpec budget = Spec(kind: GateKind.BudgetExtension) with { AllowedDecisions = [DecisionKind.Approve, DecisionKind.Reject] };
        Assert.Equal("needs_engineering_manager", Check(budget, await RequestAsync(newCap: 90)));
        Assert.Null(Check(budget, await RequestAsync(oid: TestData.EngineeringManager, newCap: 90)));
        Assert.Null(Check(budget, await RequestAsync(newCap: 60)));
        Assert.Equal("bad_cap", Check(budget, await RequestAsync(newCap: 30)));
    }

    [Fact]
    public async Task Quorum_fills_every_role_slot_with_distinct_people()
    {
        GateSpec spec = Spec(quorum: 2, slots: [new RoleSlot([ActorRole.TechLead]), new RoleSlot([ActorRole.ProductOwner])]);
        GateDecision tl = new(VerifiedActorToken.Read((await RequestAsync()).ActorToken), DecisionKind.Approve, "A", null, Now);
        GateDecision po = new(VerifiedActorToken.Read((await RequestAsync(oid: TestData.ProductOwner)).ActorToken), DecisionKind.Approve, "A", null, Now);
        GateDecision em = new(VerifiedActorToken.Read((await RequestAsync(oid: TestData.EngineeringManager)).ActorToken), DecisionKind.Approve, "A", null, Now);
        Assert.Equal(GateStatus.Open, GateRules.Evaluate(spec, [tl]));
        Assert.Equal(GateStatus.Open, GateRules.Evaluate(spec, [tl, em]));         // two people, but the PO slot is empty
        Assert.Equal(GateStatus.Approved, GateRules.Evaluate(spec, [tl, po]));
        GateDecision reject = tl with { Decision = DecisionKind.Reject };
        Assert.Equal(GateStatus.Rejected, GateRules.Evaluate(spec, [po, reject]));
        Assert.Equal(GateStatus.ChangesRequested, GateRules.Evaluate(spec, [tl with { Decision = DecisionKind.RequestChanges }]));
    }

    [Fact]
    public async Task Scope_deltas_need_a_prior_approver_while_one_is_still_eligible()
    {
        GateSpec delta = Spec(kind: GateKind.ScopeChange) with { PriorApproverOids = [TestData.Approver] };
        GateDecision em = new(VerifiedActorToken.Read((await RequestAsync(oid: TestData.EngineeringManager)).ActorToken), DecisionKind.Approve, null, null, Now);
        GateDecision prior = new(VerifiedActorToken.Read((await RequestAsync()).ActorToken), DecisionKind.Approve, null, null, Now);
        Assert.Equal(GateStatus.Open, GateRules.Evaluate(delta, [em]));
        Assert.Equal(GateStatus.Approved, GateRules.Evaluate(delta, [prior]));
        Assert.Equal(GateStatus.Approved, GateRules.Evaluate(delta with { PriorApproverOids = ["oid-left-the-team"] }, [em]));
    }

    [Fact]
    public async Task Withdraw_is_for_the_requester_or_case_owner_and_reassign_for_the_EM_or_case_owner()
    {
        string requester = await _keys.TokenAsync(TestData.Requester, ActorActions.GateWithdraw, GateId, Now);
        string other = await _keys.TokenAsync(TestData.Approver, ActorActions.GateWithdraw, GateId, Now);
        Assert.Null(GateRules.ValidateWithdraw(Spec(), GateStatus.Open, new GateCommand(requester), Now));
        Assert.Equal("not_requester_or_owner", GateRules.ValidateWithdraw(Spec(), GateStatus.Open, new GateCommand(other), Now));

        IReadOnlyList<EligibleApprover> added = [new(TestData.BackupCodeowner, [ActorRole.PlanApprover])];
        string em = await _keys.TokenAsync(TestData.EngineeringManager, ActorActions.GateReassign, GateId, Now, [ActorRole.EngineeringManager]);
        string approver = await _keys.TokenAsync(TestData.Approver, ActorActions.GateReassign, GateId, Now, [ActorRole.TechLead]);
        Assert.Null(GateRules.ValidateReassign(Spec(), GateStatus.Open, new ReassignRequest(em, added), Now));
        Assert.Equal("not_em_or_owner", GateRules.ValidateReassign(Spec(), GateStatus.Open, new ReassignRequest(approver, added), Now));
        Assert.Equal("nobody_added", GateRules.ValidateReassign(Spec(), GateStatus.Open, new ReassignRequest(em, []), Now));
    }

    [Fact]
    public void Reminders_follow_business_time_and_stop_at_the_7_day_cap()
    {
        // Friday 16:00 UTC: 4 business hours later is Monday 12:00, not Friday 20:00.
        DateTimeOffset friday = new(2026, 11, 6, 16, 0, 0, TimeSpan.Zero);
        GateSpec spec = Spec() with
        {
            OpenedAt = friday,
            Ladder = [new ReminderRung(TimeSpan.FromHours(4), false), new ReminderRung(TimeSpan.FromHours(100), true)],
        };
        IReadOnlyList<DateTimeOffset> due = ReminderSchedule.All(spec, friday);
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.Zero), due[0]);
        Assert.Equal(friday + GateSpec.MaxLifetime, due[1]);                    // capped: holidays cannot extend a gate
    }

    public void Dispose() => _keys.Dispose();
}
