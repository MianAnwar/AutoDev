using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// The <c>CaseWorkflow</c> Update validators as pure functions (spec Sections 4.2, 4.6, 4.7, 8.7 and 10.10). Each returns
/// a stable rejection code, or null when the Update may proceed. Keys and <c>now</c> are inputs, so the checks are
/// deterministic and unit-testable; the workflow throws on a non-null code so a rejected Update never reaches history.
/// </summary>
public static class CaseRules
{
    /// <summary>The roles that may re-run a phase (operator path, Section 4.7).</summary>
    public static IReadOnlyList<ActorRole> OperatorRoles { get; } = [ActorRole.PlatformOnCall, ActorRole.AiPlatformOwner];

    /// <summary>
    /// <c>RegisterMessage</c>: the case is open, the message belongs to this case and thread, and its dispatcher envelope
    /// verifies. Before the trusted keys are loaded (the first message of update-with-start), the envelope is checked
    /// after loading instead.
    /// </summary>
    public static string? RegisterMessage(CaseState state, InboundMessage message, DateTimeOffset now)
    {
        if (state.IsTerminal) return "case_closed";
        if (message.CaseId != state.CaseId) return "wrong_case";
        if (message.ThreadKey != state.ThreadKey) return "wrong_thread";
        if (!state.KeysLoaded) return null;
        EnvelopeCheck check = SignalEnvelopes.Verify(message, state.TrustedKeys, now);
        return check == EnvelopeCheck.Valid ? null : $"envelope_{check}".ToLowerInvariant();
    }

    /// <summary><c>RerunPhase</c>: an operator token bound to this case, a phase that can re-run, and a case still open.</summary>
    public static string? RerunPhase(CaseState state, RerunPhaseRequest request, DateTimeOffset now)
    {
        if (state.IsTerminal) return "case_closed";
        if (!VerifiedActorToken.TryVerifyBound(request.ActorToken, state.TrustedKeys, now, ActorActions.CaseRerun, state.WorkflowId, null,
                out VerifiedActor? actor, out TokenRejection rejection))
            return $"token_{rejection}".ToLowerInvariant();
        if (!actor.HasAnyRole(OperatorRoles)) return "missing_role";
        if (request.Phase == PhaseKind.Learn) return "phase_not_rerunnable";
        if (request.FromAttempt < 1) return "bad_attempt";
        if (request.Mode == RerunMode.Rebase && request.NewPin is null) return "rebase_needs_pin";
        if (request.Mode == RerunMode.Override && request.ConfigOverride is null && request.GuidanceRef is null) return "override_needs_change";
        // TODO(spec §4.7): guidance for Plan or Implement first needs a G1 delta approval that shows the guidance; until that
        // gate exists, such overrides are rejected rather than applied without approval.
        if (request.GuidanceRef is not null && request.Phase is PhaseKind.Plan or PhaseKind.Implement) return "guidance_needs_delta_approval";
        if (state.OnHold && state.Name == CaseStateName.Paused) return "case_paused";
        return null;
    }

    /// <summary>
    /// <c>Cancel</c> and <c>TakeOver</c>: a token for <paramref name="action"/> bound to this case, from the requester, this
    /// case's owner or an eligible approver (Section 8.5 command table). A global CaseOwner role is not enough: the case
    /// owner is a person of this case, not a group (review finding SEC-4).
    /// </summary>
    public static string? CaseCommand(CaseState state, CaseCommand command, string action, DateTimeOffset now)
    {
        if (state.IsTerminal) return "case_closed";
        if (!VerifiedActorToken.TryVerifyBound(command.ActorToken, state.TrustedKeys, now, action, state.WorkflowId, null,
                out VerifiedActor? actor, out TokenRejection rejection))
            return $"token_{rejection}".ToLowerInvariant();
        bool allowed = actor.EntraOid == state.Start.RequesterOid || (state.CaseOwnerOid.Length > 0 && actor.EntraOid == state.CaseOwnerOid)
            || state.Data.EligibleOids.Contains(actor.EntraOid);
        return allowed ? null : "not_requester_owner_or_approver";
    }

    /// <summary>
    /// <c>AdjustBudget</c> (Section 10.10, review finding SEC-4): applies only the approved decision of the case's recorded
    /// BudgetExtension gate (<see cref="CaseState.BudgetGate"/>). The cap is that decision's <c>NewCapUsd</c>, never one
    /// the request chooses, so a request naming another cap is rejected. A decision token must verify for
    /// <c>gate.decide</c> on that gate and its nonce with <c>dec</c> = Approve, from this case's owner, or from one of the
    /// gate's snapshotted engineering managers who still holds the role; above 2 times the tier cap only such an EM counts.
    /// Returns the approver in <paramref name="approverOid"/>.
    /// </summary>
    public static string? AdjustBudget(CaseState state, AdjustBudgetRequest request, DateTimeOffset now, out string? approverOid)
    {
        approverOid = null;
        if (state.IsTerminal) return "case_closed";
        if (state.BudgetGate is not { } gate || request.GateId != gate.GateId) return "wrong_gate";
        if (gate.ApprovedCapUsd is not { } approvedCap) return "decision_not_recorded";
        if (request.NewCapUsd != approvedCap) return "cap_mismatch";
        bool needsEm = gate.NeedsEngineeringManager(approvedCap);
        foreach (string token in request.DecisionTokens)
        {
            VerifiedActor? actor = VerifiedActorToken.VerifyBound(token, state.TrustedKeys, now, ActorActions.GateDecide, gate.GateId, gate.Nonce);
            if (actor?.Decision != DecisionKind.Approve) continue;
            bool owner = state.CaseOwnerOid.Length > 0 && actor.EntraOid == state.CaseOwnerOid;
            bool em = gate.EngineeringManagerOids.Contains(actor.EntraOid) && actor.HasRole(ActorRole.EngineeringManager);
            if (needsEm ? em : owner || em)
            {
                approverOid = actor.EntraOid;
                return null;
            }
        }
        return needsEm ? "needs_engineering_manager" : "no_valid_decision";
    }

    /// <summary><c>Resume</c>: the case is paused and <c>ResumeRules</c> holds (K2 and above: distinct APO and SEC).</summary>
    public static string? Resume(CaseState state, ResumeRequest request, DateTimeOffset now)
    {
        if (!state.Paused) return "not_paused";
        ResumeDecision decision = ResumeRules.Evaluate(request, state.PauseLevel, state.PauseCommandId ?? "", state.TrustedKeys, now);
        return decision.Satisfied ? null : decision.Reason;
    }
}
