using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Workflows.Gates;

/// <summary>
/// The <c>HumanGateWorkflow</c> validators and quorum rule as pure functions (spec Sections 4.6, 8.4 and 8.5). Each
/// validator returns a stable rejection code (the <c>reason</c> label of <c>autodev.gate.validator_rejections</c>), or
/// null when the Update may proceed. Keys and <c>now</c> are inputs, so validation is deterministic.
/// </summary>
public static class GateRules
{
    /// <summary>High-tier decisions need an MFA step-up within this window (Section 8.4).</summary>
    public static readonly TimeSpan StepUpWindow = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The Conditional Access authentication context a step-up must satisfy when the gate snapshot names none: the portal's
    /// default (<c>PortalIdentityOptions.StepUpAuthContext</c>). A different configured context fails closed. SnapshotGateSpec
    /// takes the context from the policy bundle (<c>approvals.yaml</c> <c>stepUpAuthContext</c>, review finding SEC-7).
    /// </summary>
    public const string DefaultStepUpAuthContext = "c1";

    /// <summary>
    /// <c>SubmitDecision</c>: the gate is open; the decision is allowed; the digest and nonce are current; a PlanApproval
    /// Approve names its option; the token verifies against the snapshot keys, is unexpired and is bound to this gate, this
    /// nonce, this decision (<c>dec</c>) and this option (<c>opt</c>), so a click cannot be resubmitted as another decision or
    /// option; the actor is in the snapshot and the snapshot roles that the token's live roles still confirm include a
    /// required role (Section 8.5, "both must pass"); separation of duties holds; the actor has not decided yet; every
    /// approval is for the same option; a step-up gate has a step-up in its required context and a written reason; the
    /// click came from a recorded card copy, or from the portal, whose requests carry no card (the portal shows the plan
    /// digest itself); acknowledgements and budget limits hold (review findings SEC-2, SEC-3, SEC-7).
    /// </summary>
    public static string? ValidateDecision(GateSpec spec, GateStatus status, IReadOnlyList<GateDecision> decisions,
        IReadOnlyList<CardCopy> cards, GateDecisionRequest request, DateTimeOffset now)
    {
        if (status != GateStatus.Open) return "gate_closed";
        if (request.GateId != spec.GateId) return "wrong_gate";
        if (request.Decision == DecisionKind.Answer) return "answers_arrive_in_thread";
        if (!spec.Allows(request.Decision)) return "decision_not_allowed";
        if (request.PlanVersion != spec.PlanVersion || request.PlanSha256 != spec.PlanSha256) return "stale_digest";
        if (request.Nonce != spec.Nonce) return "stale_card";
        if (VerifiedActorToken.RequiresOption(spec.Kind, request.Decision) && string.IsNullOrWhiteSpace(request.Option)) return "option_required";
        if (!VerifiedActorToken.TryVerifyDecision(request.ActorToken, spec.TrustedKeys, now, spec.GateId, spec.Nonce, request.Decision,
                request.Option, spec.Kind, out VerifiedActor? actor, out TokenRejection rejection))
            return $"token_{rejection}".ToLowerInvariant();
        if (!spec.TryGetRoles(actor.EntraOid, out IReadOnlyList<ActorRole>? snapshotRoles)) return "not_eligible";
        IReadOnlyList<ActorRole> roles = actor.EffectiveRoles(snapshotRoles);
        if (spec.RequiredRoles.Count > 0 && !spec.HoldsRequiredRole(roles)) return "missing_role";
        if (spec.ExcludeRequester && actor.EntraOid == spec.RequesterOid) return "requester_excluded";
        if (decisions.Any(d => d.Actor?.EntraOid == actor.EntraOid)) return "already_decided";
        if (request.Decision == DecisionKind.Approve
            && decisions.FirstOrDefault(d => d.Decision == DecisionKind.Approve) is { } first && first.Option != request.Option)
            return "option_mismatch";
        if (spec.RequiresStepUp && !actor.HasStepUpWithin(StepUpWindow, now, spec.RequiredAuthContext)) return "step_up_required";
        if (spec.RequiresStepUp && request.CommentRef is null) return "reason_required";
        if (spec.PortalOnly && actor.Source != IdentitySource.Portal) return "portal_only";
        if (actor.Source is IdentitySource.Slack or IdentitySource.Teams
            && !cards.Any(c => c.Channel == actor.CardChannel && c.MessageId == actor.CardMessageId))
            return "card_not_recorded";
        if (request.Decision == DecisionKind.Approve)
        {
            if (spec.OverlapAcknowledgementRequired && !request.OverlapAcknowledged) return "overlap_not_acknowledged";
            if (spec.QuarantineAcknowledgementRequired && !request.QuarantineAcknowledged) return "quarantine_not_acknowledged";
            if (spec.Kind == GateKind.BudgetExtension)
            {
                if (spec.Budget is not { } budget || request.NewCapUsd is not { } cap || cap <= budget.CurrentCapUsd) return "bad_cap";
                if (budget.NeedsEngineeringManager(cap) && !roles.Contains(ActorRole.EngineeringManager)) return "needs_engineering_manager";
            }
        }
        return null;
    }

    /// <summary>The roles that count for <paramref name="actor"/>: the snapshot's roles its live roles confirm (finding SEC-3).</summary>
    public static IReadOnlyList<ActorRole> EffectiveRoles(GateSpec spec, VerifiedActor actor) =>
        spec.TryGetRoles(actor.EntraOid, out IReadOnlyList<ActorRole>? roles) ? actor.EffectiveRoles(roles) : [];

    /// <summary>
    /// Fills what the snapshot activity left empty, deterministically from the snapshot itself (review findings SEC-5, SEC-7):
    /// the step-up context (<see cref="DefaultStepUpAuthContext"/>), the engineering managers (eligible people with the EM
    /// role) and the CODEOWNERS (eligible PlanApprovers and Tech Leads, who are CODEOWNERS by definition). Members the
    /// activity filled are kept. SnapshotGateSpec snapshots every CODEOWNER of the scope and the team's engineering managers
    /// itself; these fallbacks cover gates without a scope or team, and specs snapshotted before it did.
    /// </summary>
    public static GateSpec Complete(GateSpec spec) => spec with
    {
        RequiredAuthContext = spec.RequiredAuthContext ?? (spec.RequiresStepUp ? DefaultStepUpAuthContext : null),
        EngineeringManagerOids = spec.EngineeringManagerOids.Count > 0 ? spec.EngineeringManagerOids : WithRole(spec, ActorRole.EngineeringManager),
        CodeownerOids = spec.CodeownerOids.Count > 0 ? spec.CodeownerOids : WithRole(spec, ActorRole.PlanApprover, ActorRole.TechLead),
    };

    private static IReadOnlyList<string> WithRole(GateSpec spec, params ActorRole[] roles) =>
        [.. spec.Eligible.Where(e => e.Value.Any(roles.Contains)).Select(e => e.Key).Order(StringComparer.Ordinal)];

    /// <summary><c>Withdraw</c>: a <c>gate.withdraw</c> token bound to this gate, from the requester or the case owner.</summary>
    public static string? ValidateWithdraw(GateSpec spec, GateStatus status, GateCommand command, DateTimeOffset now)
    {
        if (status != GateStatus.Open) return "gate_closed";
        if (!VerifiedActorToken.TryVerifyBound(command.ActorToken, spec.TrustedKeys, now, ActorActions.GateWithdraw, spec.GateId, null,
                out VerifiedActor? actor, out TokenRejection rejection))
            return $"token_{rejection}".ToLowerInvariant();
        return actor.EntraOid == spec.RequesterOid || actor.EntraOid == spec.CaseOwnerOid ? null : "not_requester_or_owner";
    }

    /// <summary>
    /// <c>Reassign</c> (Sections 4.6 and 8.4, review finding SEC-5): a <c>gate.reassign</c> token from the case owner, or from
    /// an engineering manager the snapshot names (<see cref="GateSpec.EngineeringManagerOids"/>) who still holds the role.
    /// Everyone added must be a snapshotted CODEOWNER of the scope (<see cref="GateSpec.CodeownerOids"/>) and not the caller;
    /// the roles the request names are ignored (<see cref="GateSpec.Reassigned"/> grants PlanApprover only).
    /// </summary>
    public static string? ValidateReassign(GateSpec spec, GateStatus status, ReassignRequest request, DateTimeOffset now)
    {
        if (status != GateStatus.Open) return "gate_closed";
        if (request.AddedCodeowners.Count == 0) return "nobody_added";
        if (!VerifiedActorToken.TryVerifyBound(request.ActorToken, spec.TrustedKeys, now, ActorActions.GateReassign, spec.GateId, null,
                out VerifiedActor? actor, out TokenRejection rejection))
            return $"token_{rejection}".ToLowerInvariant();
        bool owner = spec.CaseOwnerOid.Length > 0 && actor.EntraOid == spec.CaseOwnerOid;
        bool em = spec.EngineeringManagerOids.Contains(actor.EntraOid) && actor.HasRole(ActorRole.EngineeringManager);
        if (!owner && !em) return "not_em_or_owner";
        if (request.AddedCodeowners.Any(a => a.EntraOid == actor.EntraOid)) return "self_added";
        return request.AddedCodeowners.All(a => spec.CodeownerOids.Contains(a.EntraOid)) ? null : "not_codeowner";
    }

    /// <summary>
    /// The gate status after the recorded decisions: reject, request changes and every non-approval decision close at
    /// once; approvals close when the quorum is met by distinct people filling every role slot (Section 8.4).
    /// </summary>
    public static GateStatus Evaluate(GateSpec spec, IReadOnlyList<GateDecision> decisions)
    {
        foreach (GateDecision decision in decisions)
        {
            switch (decision.Decision)
            {
                case DecisionKind.Reject:
                    return GateStatus.Rejected;
                case DecisionKind.RequestChanges:
                    return GateStatus.ChangesRequested;
                case DecisionKind.Answer:
                    return GateStatus.Answered;
                case DecisionKind.Approve:
                    break;
                default:
                    return GateStatus.Decided;
            }
        }
        return QuorumMet(spec, decisions) ? GateStatus.Approved : GateStatus.Open;
    }

    /// <summary>
    /// True when the approving decisions meet <see cref="GateSpec.Quorum"/> and fill every role slot with distinct people.
    /// Only approvals of one option count (the first approval's), and each approver fills slots with the effective roles
    /// recorded with the decision, falling back to the snapshot for decisions recorded before them (findings SEC-2, SEC-3).
    /// </summary>
    public static bool QuorumMet(GateSpec spec, IReadOnlyList<GateDecision> decisions)
    {
        List<GateDecision> approvals = [.. decisions.Where(d => d.Decision == DecisionKind.Approve && d.Actor is not null)];
        if (approvals.Count == 0) return false;
        string? option = approvals[0].Option;
        var roles = new Dictionary<string, IReadOnlyList<ActorRole>>(StringComparer.Ordinal);
        foreach (GateDecision approval in approvals.Where(a => a.Option == option))
        {
            string oid = approval.Actor!.EntraOid;
            if (!roles.ContainsKey(oid)) roles[oid] = approval.EffectiveRoles ?? (spec.TryGetRoles(oid, out IReadOnlyList<ActorRole>? r) ? r : []);
        }
        List<string> approvers = [.. roles.Keys];
        if (approvers.Count < Math.Max(1, spec.Quorum)) return false;
        if (spec.Kind == GateKind.ScopeChange)
        {
            // At least one prior approver, if any is still eligible (Section 8.4 delta approval).
            List<string> stillEligible = [.. spec.PriorApproverOids.Where(spec.Eligible.ContainsKey)];
            if (stillEligible.Count > 0 && !approvers.Any(stillEligible.Contains)) return false;
        }
        return spec.RoleSlots.Count == 0 || FillSlots(spec.RoleSlots, 0, approvers, roles, new HashSet<string>(StringComparer.Ordinal));
    }

    private static bool FillSlots(IReadOnlyList<RoleSlot> slots, int index, List<string> approvers,
        IReadOnlyDictionary<string, IReadOnlyList<ActorRole>> roles, HashSet<string> used)
    {
        if (index == slots.Count) return true;
        foreach (string approver in approvers)
        {
            if (used.Contains(approver) || !slots[index].AnyOf.Any(roles[approver].Contains)) continue;
            used.Add(approver);
            if (FillSlots(slots, index + 1, approvers, roles, used)) return true;
            used.Remove(approver);
        }
        return false;
    }
}
