using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Gates;
using AutoDev.Workflows.Tests.Support;
using static AutoDev.Workflows.Tests.Support.States;

namespace AutoDev.Workflows.Tests.Unit;

/// <summary>
/// The validators of the 2026-11-28 review fixes on pure functions: option binding (SEC-2), live roles (SEC-3), budget
/// and case commands (SEC-4), reassignment (SEC-5) and step-up context and reason (SEC-7).
/// </summary>
public sealed class ReviewFixRulesTests : IDisposable
{
    private static readonly DateTimeOffset Now = T0;
    private const string GateId = "case/AD-2026-004211/gate/1";
    private static readonly string CaseWorkflowId = WorkflowIds.Case(CaseId);
    private readonly TestKeys _keys = new();

    private GateSpec Spec(RiskTier tier = RiskTier.Medium, int quorum = 1, IReadOnlyList<RoleSlot>? slots = null) => new()
    {
        GateId = GateId, CaseId = CaseId, Tenant = TestData.Tenant, Kind = GateKind.PlanApproval, PlanVersion = 1, PlanSha256 = "sha-v1",
        Nonce = "nonce-1", Tier = tier, Quorum = quorum, RoleSlots = slots ?? [],
        RequiredRoles = [ActorRole.PlanApprover, ActorRole.TechLead, ActorRole.ProductOwner, ActorRole.EngineeringManager],
        Eligible = new Dictionary<string, IReadOnlyList<ActorRole>>
        {
            [TestData.Approver] = [ActorRole.PlanApprover, ActorRole.TechLead],
            [TestData.ProductOwner] = [ActorRole.ProductOwner],
            [TestData.EngineeringManager] = [ActorRole.EngineeringManager],
        },
        AllowedDecisions = [DecisionKind.Approve, DecisionKind.Reject, DecisionKind.RequestChanges],
        RequesterOid = TestData.Requester, CaseOwnerOid = TestData.Owner, RequiresStepUp = tier == RiskTier.High,
        RequiredAuthContext = tier == RiskTier.High ? "c1" : null, CodeownerOids = [TestData.Approver, TestData.BackupCodeowner],
        EngineeringManagerOids = [TestData.EngineeringManager], TrustedKeys = _keys.Trusted, Calendar = BusinessCalendar.Standard(),
        Channel = TestData.Channel, OpenedAt = Now,
    };

    private async Task<GateDecisionRequest> RequestAsync(string oid, IReadOnlyList<ActorRole> roles, DecisionKind decision = DecisionKind.Approve,
        string? option = "A", string? tokenOption = "A", InboxRef? comment = null, string authContext = "c1")
    {
        string token = await _keys.TokenAsync(oid, ActorActions.GateDecide, GateId, Now, roles, "nonce-1", decision: decision, option: tokenOption,
            authContext: authContext);
        return new GateDecisionRequest(GateId, 1, "sha-v1", "nonce-1", token, decision, option, comment);
    }

    private static string? Check(GateSpec spec, GateDecisionRequest request, IReadOnlyList<GateDecision>? decisions = null) =>
        GateRules.ValidateDecision(spec, GateStatus.Open, decisions ?? [], [], request, Now);

    private static GateDecision Recorded(GateDecisionRequest request, IReadOnlyList<ActorRole>? effective = null) =>
        new(VerifiedActorToken.Read(request.ActorToken), request.Decision, request.Option, request.CommentRef, Now, request.ActorToken, null, effective);

    // SEC-2: approvals are bound to one plan option.

    [Fact]
    public async Task A_PlanApproval_approve_must_name_its_option_and_the_token_must_carry_the_same_one()
    {
        IReadOnlyList<ActorRole> roles = [ActorRole.PlanApprover, ActorRole.TechLead];
        Assert.Null(Check(Spec(), await RequestAsync(TestData.Approver, roles)));
        Assert.Equal("option_required", Check(Spec(), await RequestAsync(TestData.Approver, roles, option: null, tokenOption: null)));
        Assert.Equal("token_wrongoption", Check(Spec(), await RequestAsync(TestData.Approver, roles, option: "A", tokenOption: null)));
        Assert.Equal("token_wrongoption", Check(Spec(), await RequestAsync(TestData.Approver, roles, option: "A", tokenOption: "B")));
        // Rejections need no option.
        Assert.Null(Check(Spec(), await RequestAsync(TestData.Approver, roles, DecisionKind.Reject, option: null, tokenOption: null)));
    }

    [Fact]
    public async Task Approvals_of_different_options_never_count_towards_one_quorum()
    {
        GateSpec spec = Spec(quorum: 2);
        GateDecision first = Recorded(await RequestAsync(TestData.Approver, [ActorRole.PlanApprover, ActorRole.TechLead]));
        GateDecisionRequest other = await RequestAsync(TestData.ProductOwner, [ActorRole.ProductOwner], option: "B", tokenOption: "B");
        Assert.Equal("option_mismatch", Check(spec, other, [first]));
        // Even if such a decision were recorded, it does not complete the quorum.
        Assert.Equal(GateStatus.Open, GateRules.Evaluate(spec, [first, Recorded(other)]));
        Assert.Equal(GateStatus.Approved, GateRules.Evaluate(spec,
            [first, Recorded(await RequestAsync(TestData.ProductOwner, [ActorRole.ProductOwner]))]));
    }

    // SEC-3: the snapshot role must still be confirmed by the token's live roles.

    [Fact]
    public async Task A_snapshot_role_the_live_token_no_longer_holds_does_not_count()
    {
        // Removed from grp-autodev-approvers since the gate opened: the live token carries no PlanApprover or TechLead.
        Assert.Equal("missing_role", Check(Spec(), await RequestAsync(TestData.Approver, [])));
        Assert.Null(Check(Spec(), await RequestAsync(TestData.Approver, [ActorRole.TechLead])));
        // Contextual roles are decided by object ID, so a requester-only gate needs no live role.
        GateSpec duplicate = Spec() with
        {
            Kind = GateKind.DuplicateConfirmation, RequiredRoles = [ActorRole.Requester], ExcludeRequester = false,
            AllowedDecisions = [DecisionKind.ConfirmDuplicate], Eligible = new Dictionary<string, IReadOnlyList<ActorRole>> { [TestData.Requester] = [ActorRole.Requester] },
        };
        Assert.Null(Check(duplicate, await RequestAsync(TestData.Requester, [], DecisionKind.ConfirmDuplicate, option: null, tokenOption: null)));
    }

    [Fact]
    public async Task Role_slots_are_filled_with_the_recorded_effective_roles()
    {
        GateSpec spec = Spec(quorum: 2, slots: [new RoleSlot([ActorRole.TechLead]), new RoleSlot([ActorRole.ProductOwner])]);
        GateDecisionRequest tl = await RequestAsync(TestData.Approver, [ActorRole.PlanApprover]);   // TechLead no longer live
        GateDecisionRequest po = await RequestAsync(TestData.ProductOwner, [ActorRole.ProductOwner]);
        IReadOnlyList<ActorRole> effective = VerifiedActorToken.Read(tl.ActorToken).EffectiveRoles([ActorRole.PlanApprover, ActorRole.TechLead]);
        Assert.Equal([ActorRole.PlanApprover], effective);
        Assert.Equal(GateStatus.Open, GateRules.Evaluate(spec, [Recorded(tl, effective), Recorded(po, [ActorRole.ProductOwner])]));
        Assert.Equal(GateStatus.Approved, GateRules.Evaluate(spec, [Recorded(tl, [ActorRole.TechLead]), Recorded(po, [ActorRole.ProductOwner])]));
    }

    // SEC-7: step-up in the gate's context, and a written reason.

    [Fact]
    public async Task A_step_up_gate_needs_its_auth_context_and_a_written_reason()
    {
        IReadOnlyList<ActorRole> roles = [ActorRole.PlanApprover, ActorRole.TechLead];
        InboxRef reason = TestData.Inbox("reason", Now);
        Assert.Null(Check(Spec(RiskTier.High), await RequestAsync(TestData.Approver, roles, comment: reason)));
        Assert.Equal("reason_required", Check(Spec(RiskTier.High), await RequestAsync(TestData.Approver, roles)));
        Assert.Equal("step_up_required", Check(Spec(RiskTier.High), await RequestAsync(TestData.Approver, roles, comment: reason, authContext: "c0")));
    }

    [Fact]
    public void Complete_fills_what_the_snapshot_left_empty_and_keeps_what_it_filled()
    {
        GateSpec bare = Spec(RiskTier.High) with { RequiredAuthContext = null, CodeownerOids = [], EngineeringManagerOids = [] };
        GateSpec completed = GateRules.Complete(bare);
        Assert.Equal(GateRules.DefaultStepUpAuthContext, completed.RequiredAuthContext);
        Assert.Equal([TestData.EngineeringManager], completed.EngineeringManagerOids);
        Assert.Equal([TestData.Approver], completed.CodeownerOids);
        Assert.Null(GateRules.Complete(Spec() with { RequiredAuthContext = null }).RequiredAuthContext);
        Assert.Equal([TestData.Approver, TestData.BackupCodeowner], GateRules.Complete(Spec()).CodeownerOids);
    }

    // SEC-5: who may reassign, and whom.

    [Fact]
    public async Task Reassign_is_for_the_case_owner_or_a_snapshotted_EM_and_adds_only_other_CODEOWNERS()
    {
        GateSpec spec = Spec();
        async Task<string> Token(string oid, params ActorRole[] roles) => await _keys.TokenAsync(oid, ActorActions.GateReassign, GateId, Now, roles);
        IReadOnlyList<EligibleApprover> backup = [new(TestData.BackupCodeowner, [ActorRole.EngineeringManager, ActorRole.TechLead])];

        Assert.Null(GateRules.ValidateReassign(spec, GateStatus.Open, new ReassignRequest(await Token(TestData.Owner), backup), Now));
        Assert.Null(GateRules.ValidateReassign(spec, GateStatus.Open, new ReassignRequest(await Token(TestData.EngineeringManager, ActorRole.EngineeringManager), backup), Now));
        // Any EM of the organization is not enough, nor a snapshotted EM who lost the role.
        Assert.Equal("not_em_or_owner", GateRules.ValidateReassign(spec, GateStatus.Open,
            new ReassignRequest(await Token("oid-other-em", ActorRole.EngineeringManager), backup), Now));
        Assert.Equal("not_em_or_owner", GateRules.ValidateReassign(spec, GateStatus.Open, new ReassignRequest(await Token(TestData.EngineeringManager), backup), Now));
        // Only CODEOWNERS of the scope, never the caller.
        Assert.Equal("not_codeowner", GateRules.ValidateReassign(spec, GateStatus.Open,
            new ReassignRequest(await Token(TestData.Owner), [new("oid-stranger", [ActorRole.PlanApprover])]), Now));
        Assert.Equal("self_added", GateRules.ValidateReassign(spec with { CodeownerOids = [TestData.Owner] }, GateStatus.Open,
            new ReassignRequest(await Token(TestData.Owner), [new(TestData.Owner, [ActorRole.PlanApprover])]), Now));
        // The roles the caller names are ignored.
        Assert.Equal([ActorRole.PlanApprover], spec.Reassigned(backup, Guid.Empty).Eligible[TestData.BackupCodeowner]);
    }

    // SEC-4: case commands and AdjustBudget.

    [Fact]
    public async Task A_global_CaseOwner_role_does_not_cancel_or_take_over_someone_elses_case()
    {
        CaseState s = Implementing().WithTrustedKeys(_keys.Trusted);
        string impostor = await _keys.TokenAsync("oid-another-owner", ActorActions.CaseCancel, CaseWorkflowId, Now, [ActorRole.CaseOwner]);
        Assert.Equal("not_requester_owner_or_approver", CaseRules.CaseCommand(s, new CaseCommand(impostor), ActorActions.CaseCancel, Now));
        string owner = await _keys.TokenAsync(TestData.Owner, ActorActions.CaseCancel, CaseWorkflowId, Now);
        Assert.Null(CaseRules.CaseCommand(s, new CaseCommand(owner), ActorActions.CaseCancel, Now));
    }

    [Fact]
    public async Task AdjustBudget_applies_only_the_recorded_budget_gate_decision()
    {
        const string budgetGate = "case/AD-2026-004211/gate/2";
        GateSpec spec = Spec() with
        {
            GateId = budgetGate, Kind = GateKind.BudgetExtension, Nonce = "nonce-b", Budget = new BudgetRequestInfo(35, 10, 20, 40, 40),
            AllowedDecisions = [DecisionKind.Approve, DecisionKind.Reject],
        };
        CaseState implementing = Implementing().WithTrustedKeys(_keys.Trusted);
        CaseState waiting = (implementing with { Data = implementing.Data with { SpentUsd = 35 } }).Apply(new BudgetWaitRequired(10), Now).WithoutLease();
        CaseState open = waiting.WithGateOpened(spec);
        async Task<string> Approve(string oid, string gate = budgetGate, string nonce = "nonce-b", params ActorRole[] roles) =>
            await _keys.TokenAsync(oid, ActorActions.GateDecide, gate, Now, roles, nonce, decision: DecisionKind.Approve);
        ArtifactRef decisionRef = TestData.Ref(ArtifactTypes.GateDecision, "d");

        // Another gate of the case, or the budget gate before its decision is recorded, is refused.
        Assert.Equal("wrong_gate", CaseRules.AdjustBudget(open, new AdjustBudgetRequest(GateId, 60, [await Approve(TestData.Owner, GateId, "nonce-1")], decisionRef), Now, out _));
        Assert.Equal("decision_not_recorded", CaseRules.AdjustBudget(open, new AdjustBudgetRequest(budgetGate, 60, [await Approve(TestData.Owner)], decisionRef), Now, out _));

        GateDecision approval = new(VerifiedActorToken.Read(await Approve(TestData.Owner)), DecisionKind.Approve, null, null, Now, NewCapUsd: 60);
        CaseState approved = open.Apply(new GateOutcome(GateKind.BudgetExtension, budgetGate, new GateResult(GateStatus.Approved, [approval]), spec), Now);
        Assert.Equal(60m, approved.BudgetGate?.ApprovedCapUsd);

        // The cap is the decision's, not the request's; the approver is this case's owner or a snapshotted EM.
        Assert.Equal("cap_mismatch", CaseRules.AdjustBudget(approved, new AdjustBudgetRequest(budgetGate, 500, [await Approve(TestData.Owner)], decisionRef), Now, out _));
        Assert.Equal("no_valid_decision", CaseRules.AdjustBudget(approved,
            new AdjustBudgetRequest(budgetGate, 60, [await Approve("oid-another-owner", roles: [ActorRole.CaseOwner])], decisionRef), Now, out _));
        Assert.Equal("no_valid_decision", CaseRules.AdjustBudget(approved,
            new AdjustBudgetRequest(budgetGate, 60, [await Approve("oid-other-em", roles: [ActorRole.EngineeringManager])], decisionRef), Now, out _));
        Assert.Equal("no_valid_decision", CaseRules.AdjustBudget(approved,
            new AdjustBudgetRequest(budgetGate, 60, [await Approve(TestData.Owner, nonce: "nonce-old")], decisionRef), Now, out _));
        Assert.Null(CaseRules.AdjustBudget(approved, new AdjustBudgetRequest(budgetGate, 60, [await Approve(TestData.Owner)], decisionRef), Now, out string? approver));
        Assert.Equal(TestData.Owner, approver);
        CaseState reapplied = approved.WithActionsDone().WithBudgetAdjusted(Now);
        Assert.Equal(60m, reapplied.Data.CaseCapUsd);
        Assert.Contains(reapplied.Outbox, a => a.Kind == CaseActionKind.AdjustBudget && a.NewCapUsd == 60 && a.EventKey == $"budget-extension:{budgetGate}");
    }

    public void Dispose() => _keys.Dispose();
}
