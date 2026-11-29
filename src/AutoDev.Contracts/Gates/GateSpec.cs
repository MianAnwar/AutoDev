using System.Diagnostics.CodeAnalysis;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Gates;

/// <summary>
/// The <c>HumanGateWorkflow</c> input, snapshotted by <c>SnapshotGateSpec</c> when the gate opens (spec Sections 4.2 and
/// 4.6): <c>GateSpec{kind, planVersion, planSha256, baseSha, eligibleSnapshot, quorum, requiredRoles, tier,
/// requiresStepUp, ladder, trustedKeys, calendar, expiry}</c>, so later validation is deterministic.
/// </summary>
public sealed record GateSpec
{
    /// <summary>Gate lifetime is always under 7 calendar days (Pinned workflow; Section 8.4).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(7);

    /// <summary>The gate workflow ID <c>case/{caseId}/gate/{n}</c>; actor tokens are bound to it.</summary>
    public required string GateId { get; init; }

    public required string CaseId { get; init; }

    public required string Tenant { get; init; }

    public required GateKind Kind { get; init; }

    public int PlanVersion { get; init; }

    public string PlanSha256 { get; init; } = "";

    public string BaseSha { get; init; } = "";

    /// <summary>The card nonce; <c>Reassign</c> replaces it so older cards go stale.</summary>
    public required string Nonce { get; init; }

    public RiskTier? Tier { get; init; }

    public int Quorum { get; init; } = 1;

    /// <summary>The union of roles that may decide (the validator checks overlap).</summary>
    public IReadOnlyList<ActorRole> RequiredRoles { get; init; } = [];

    /// <summary>Distinct-person slots that make a quorum.</summary>
    public IReadOnlyList<RoleSlot> RoleSlots { get; init; } = [];

    /// <summary>Eligible approvers by Entra object ID, with their roles.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ActorRole>> Eligible { get; init; } = new Dictionary<string, IReadOnlyList<ActorRole>>();

    /// <summary>The decisions this gate accepts (for example GrantAttempts only for escalations from Implementing or Verifying).</summary>
    public IReadOnlyList<DecisionKind> AllowedDecisions { get; init; } = [];

    /// <summary>Requester self-approval is allowed only for the docs-only and tests-only classes.</summary>
    public bool ExcludeRequester { get; init; } = true;

    public required string RequesterOid { get; init; }

    public required string CaseOwnerOid { get; init; }

    /// <summary>Set for every High-tier gate: an MFA step-up within 10 minutes is required.</summary>
    public bool RequiresStepUp { get; init; }

    /// <summary>
    /// The Conditional Access authentication context (an <c>acrs</c> value) the step-up must have satisfied (Section 8.5,
    /// review finding SEC-7). Null means any context; set it whenever <see cref="RequiresStepUp"/> is set.
    /// </summary>
    public string? RequiredAuthContext { get; init; }

    /// <summary>
    /// The CODEOWNERS of <see cref="ScopePaths"/> by Entra object ID, snapshotted when the gate opens. <c>Reassign</c> may
    /// add only these people (review finding SEC-5); empty means nobody can be added.
    /// </summary>
    public IReadOnlyList<string> CodeownerOids { get; init; } = [];

    /// <summary>
    /// The owning team's engineering managers by Entra object ID, from routing, snapshotted when the gate opens. Only they
    /// (or the case owner) may reassign the gate or approve a BudgetExtension as EM (review findings SEC-4, SEC-5).
    /// </summary>
    public IReadOnlyList<string> EngineeringManagerOids { get; init; } = [];

    /// <summary>High tier and security-sensitive cases decide in the portal only.</summary>
    public bool PortalOnly { get; init; }

    public IReadOnlyList<ReminderRung> Ladder { get; init; } = [];

    public required TrustedKeys TrustedKeys { get; init; }

    public required BusinessCalendar Calendar { get; init; }

    /// <summary>Expiry by tier (DuplicateConfirmation: 1 business day), capped by <see cref="MaxLifetime"/>.</summary>
    public TimeSpan Expiry { get; init; }

    public DateTimeOffset OpenedAt { get; init; }

    public string PolicyVersion { get; init; } = "";

    /// <summary>Where the card goes (requester thread, AppSec channel or <c>#autodev-shadow</c>).</summary>
    public required ChannelRef Channel { get; init; }

    /// <summary>What the gate decides on: proposal, questions, duplicate verdict, escalation package or delta.</summary>
    public ArtifactRef? Subject { get; init; }

    public IReadOnlyList<string> ScopePaths { get; init; } = [];

    public bool SecuritySensitive { get; init; }

    /// <summary>An overlap banner the approver must acknowledge (Section 2.3 row 22a).</summary>
    public bool OverlapAcknowledgementRequired { get; init; }

    /// <summary>Quarantined text the approver must acknowledge (decision D19).</summary>
    public bool QuarantineAcknowledgementRequired { get; init; }

    /// <summary>For ScopeChange gates: prior approvers, at least one of whom must approve if still eligible.</summary>
    public IReadOnlyList<string> PriorApproverOids { get; init; } = [];

    /// <summary>For BudgetExtension gates.</summary>
    public BudgetRequestInfo? Budget { get; init; }

    public int SchemaVersion { get; init; } = 1;

    /// <summary>Looks up an approver's snapshotted roles.</summary>
    public bool TryGetRoles(string entraOid, [NotNullWhen(true)] out IReadOnlyList<ActorRole>? roles) => Eligible.TryGetValue(entraOid, out roles);

    /// <summary>True when <paramref name="roles"/> overlap <see cref="RequiredRoles"/>.</summary>
    public bool HoldsRequiredRole(IReadOnlyList<ActorRole> roles) => roles.Any(RequiredRoles.Contains);

    /// <summary>True when the gate accepts <paramref name="decision"/>.</summary>
    public bool Allows(DecisionKind decision) => AllowedDecisions.Contains(decision);

    /// <summary>The expiry, hard-capped at 7 calendar days.</summary>
    public TimeSpan EffectiveExpiry() => Expiry > MaxLifetime || Expiry <= TimeSpan.Zero ? MaxLifetime : Expiry;

    /// <summary>The roles a <c>Reassign</c> grants an added CODEOWNER, whatever roles the request names (review finding SEC-5).</summary>
    public static IReadOnlyList<ActorRole> ReassignedRoles { get; } = [ActorRole.PlanApprover];

    /// <summary>
    /// <c>Reassign</c> (Section 4.6): adds named CODEOWNERS to the eligible set and issues a new nonce. Each added person
    /// gets only <see cref="ReassignedRoles"/>: the roles in <paramref name="added"/> are caller input and are ignored, and
    /// people already eligible keep their snapshotted roles. The validator checks who may be added
    /// (<see cref="CodeownerOids"/>). Pass <c>Workflow.NewGuid()</c> so it is deterministic.
    /// </summary>
    public GateSpec Reassigned(IReadOnlyList<EligibleApprover> added, Guid nonce)
    {
        var eligible = Eligible.ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        foreach (EligibleApprover approver in added)
        {
            eligible[approver.EntraOid] = eligible.TryGetValue(approver.EntraOid, out IReadOnlyList<ActorRole>? existing)
                ? existing.Union(ReassignedRoles).ToList()
                : ReassignedRoles.ToList();
        }
        return this with { Eligible = eligible, Nonce = nonce.ToString("N") };
    }
}
