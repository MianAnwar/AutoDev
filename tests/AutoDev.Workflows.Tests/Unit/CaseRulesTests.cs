using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Tests.Support;
using static AutoDev.Workflows.Tests.Support.States;

namespace AutoDev.Workflows.Tests.Unit;

/// <summary>The <c>CaseWorkflow</c> Update validators (spec Sections 4.2, 4.7, 8.7 and 10.10).</summary>
public sealed class CaseRulesTests : IDisposable
{
    private readonly TestKeys _keys = new();
    private static readonly string CaseWorkflowId = WorkflowIds.Case(CaseId);

    private CaseState Keyed(CaseState state) => state.WithTrustedKeys(_keys.Trusted);

    [Fact]
    public async Task RegisterMessage_needs_this_thread_and_a_dispatcher_signature()
    {
        CaseState s = Keyed(Triaging());
        InboundMessage message = TestData.Message(s.Start, TestData.Inbox("Ev9", T0), InboundMessageKind.ThreadReply, T0);
        Assert.Equal("envelope_missing", CaseRules.RegisterMessage(s, message, T0));
        InboundMessage signed = message with { Envelope = await _keys.SignAsync(message, T0) };
        Assert.Null(CaseRules.RegisterMessage(s, signed, T0));
        Assert.Equal("wrong_thread", CaseRules.RegisterMessage(s, signed with { ThreadKey = "slack:T/C/other" }, T0));
        // A lease-signing key cannot vouch for a dispatcher message, even with a valid signature.
        byte[] input = SignalEnvelopes.SigningInput(message, _keys.Lease.KeyId, T0, T0.AddHours(1), "n");
        string signature = System.Buffers.Text.Base64Url.EncodeToString(await _keys.Lease.SignAsync(input, TestContext.Current.CancellationToken));
        InboundMessage forged = message with { Envelope = new SignedEnvelope(_keys.Lease.KeyId, T0, T0.AddHours(1), "n", signature) };
        Assert.Equal("envelope_wrongpurpose", CaseRules.RegisterMessage(s, forged, T0));
        // Before the keys load (the update-with-start message) it is accepted provisionally and verified after loading.
        Assert.Null(CaseRules.RegisterMessage(CaseState.From(TestData.Start(CaseId, T0)), message, T0));
    }

    [Fact]
    public async Task RerunPhase_needs_an_operator_token_bound_to_this_case()
    {
        CaseState parked = Keyed(Implementing().Apply(new InfrastructureFault(ErrorTypes.SpendLimit, ParkReason.SpendLimit), T0));
        string ops = await _keys.TokenAsync(TestData.Operator, ActorActions.CaseRerun, CaseWorkflowId, T0, [ActorRole.PlatformOnCall]);
        string dev = await _keys.TokenAsync(TestData.Approver, ActorActions.CaseRerun, CaseWorkflowId, T0, [ActorRole.TechLead]);
        string otherCase = await _keys.TokenAsync(TestData.Operator, ActorActions.CaseRerun, "case/AD-2026-000001", T0, [ActorRole.PlatformOnCall]);
        Assert.Null(CaseRules.RerunPhase(parked, new RerunPhaseRequest(ops, PhaseKind.Implement, 1, RerunMode.Retry, "limit_raised"), T0));
        Assert.Equal("missing_role", CaseRules.RerunPhase(parked, new RerunPhaseRequest(dev, PhaseKind.Implement, 1, RerunMode.Retry, "x"), T0));
        Assert.Equal("token_wrongsubject", CaseRules.RerunPhase(parked, new RerunPhaseRequest(otherCase, PhaseKind.Implement, 1, RerunMode.Retry, "x"), T0));
        Assert.Equal("rebase_needs_pin", CaseRules.RerunPhase(parked, new RerunPhaseRequest(ops, PhaseKind.Implement, 1, RerunMode.Rebase, "x"), T0));
        Assert.Equal("guidance_needs_delta_approval", CaseRules.RerunPhase(parked,
            new RerunPhaseRequest(ops, PhaseKind.Plan, 1, RerunMode.Override, "x", GuidanceRef: TestData.Inbox("g", T0)), T0));
    }

    [Fact]
    public async Task Cancel_and_TakeOver_are_for_the_requester_case_owner_or_eligible_approvers()
    {
        CaseState s = Keyed(Implementing());
        foreach (string oid in new[] { TestData.Requester, TestData.Owner, TestData.Approver })
        {
            string token = await _keys.TokenAsync(oid, ActorActions.CaseCancel, CaseWorkflowId, T0);
            Assert.Null(CaseRules.CaseCommand(s, new CaseCommand(token), ActorActions.CaseCancel, T0));
        }
        string stranger = await _keys.TokenAsync("oid-stranger", ActorActions.CaseCancel, CaseWorkflowId, T0);
        Assert.Equal("not_requester_owner_or_approver", CaseRules.CaseCommand(s, new CaseCommand(stranger), ActorActions.CaseCancel, T0));
        string wrongAction = await _keys.TokenAsync(TestData.Requester, ActorActions.CaseCancel, CaseWorkflowId, T0);
        Assert.Equal("token_wrongaction", CaseRules.CaseCommand(s, new CaseCommand(wrongAction), ActorActions.CaseTakeOver, T0));
    }

    [Fact]
    public async Task AdjustBudget_applies_only_a_signed_decision_owner_up_to_2x_EM_above()
    {
        // The recorded BudgetExtension gate (finding SEC-4); its approved cap decides whether the EM is needed.
        string gate = $"{CaseWorkflowId}/gate/2";
        CaseState Recorded(decimal cap) => Keyed(Implementing()) with
        {
            BudgetGate = new BudgetGate(gate, "nonce-b", [TestData.EngineeringManager], 40, cap, TestData.Owner),
        };
        Task<string> Token(string oid, DecisionKind? decision, params ActorRole[] roles) =>
            _keys.TokenAsync(oid, ActorActions.GateDecide, gate, T0, roles, "nonce-b", decision: decision);
        string owner = await Token(TestData.Owner, DecisionKind.Approve, ActorRole.CaseOwner);
        string em = await Token(TestData.EngineeringManager, DecisionKind.Approve, ActorRole.EngineeringManager);
        string rejected = await Token(TestData.Owner, DecisionKind.Reject, ActorRole.CaseOwner);
        string unbound = await Token(TestData.Owner, null, ActorRole.CaseOwner);
        ArtifactRef decision = TestData.Ref("gate.decision", "d");
        // Only a token whose dec claim is Approve extends the budget: a Reject click or a token without dec never does.
        Assert.Equal("no_valid_decision", CaseRules.AdjustBudget(Recorded(60), new AdjustBudgetRequest(gate, 60, [rejected, unbound], decision), T0, out _));
        Assert.Null(CaseRules.AdjustBudget(Recorded(60), new AdjustBudgetRequest(gate, 60, [owner], decision), T0, out string? approver));
        Assert.Equal(TestData.Owner, approver);
        Assert.Equal("needs_engineering_manager", CaseRules.AdjustBudget(Recorded(90), new AdjustBudgetRequest(gate, 90, [owner], decision), T0, out _));
        Assert.Null(CaseRules.AdjustBudget(Recorded(90), new AdjustBudgetRequest(gate, 90, [owner, em], decision), T0, out _));
        Assert.Equal("wrong_gate", CaseRules.AdjustBudget(Recorded(60), new AdjustBudgetRequest("case/AD-2026-000001/gate/1", 60, [owner], decision), T0, out _));
        Assert.Equal("cap_mismatch", CaseRules.AdjustBudget(Recorded(60), new AdjustBudgetRequest(gate, 30, [owner], decision), T0, out _));
    }

    [Fact]
    public async Task Resume_from_K2_needs_distinct_APO_and_SEC_assertions()
    {
        PauseCommand pause = new("ks-7", PauseLevel.K2, KillSwitchScope.Global, "change_freeze", T0);
        CaseState paused = Keyed(Implementing()).WithPause(pause, T0);
        string apo = await _keys.TokenAsync(TestData.PlatformOwner, ActorActions.CaseResume, pause.CommandId, T0, [ActorRole.AiPlatformOwner]);
        string sec = await _keys.TokenAsync(TestData.Security, ActorActions.CaseResume, pause.CommandId, T0, [ActorRole.SecurityChampion]);
        string both = await _keys.TokenAsync(TestData.PlatformOwner, ActorActions.CaseResume, pause.CommandId, T0, [ActorRole.AiPlatformOwner, ActorRole.SecurityChampion]);
        Assert.Equal("needs_distinct_apo_and_sec", CaseRules.Resume(paused, new ResumeRequest([apo], pause.CommandId), T0));
        Assert.Equal("needs_distinct_apo_and_sec", CaseRules.Resume(paused, new ResumeRequest([both], pause.CommandId), T0));
        Assert.Null(CaseRules.Resume(paused, new ResumeRequest([apo, sec], pause.CommandId), T0));
        Assert.Equal("wrong_pause_command", CaseRules.Resume(paused, new ResumeRequest([apo, sec], "ks-other"), T0));
        Assert.Equal("not_paused", CaseRules.Resume(Keyed(Implementing()), new ResumeRequest([apo, sec], pause.CommandId), T0));
    }

    public void Dispose() => _keys.Dispose();
}
