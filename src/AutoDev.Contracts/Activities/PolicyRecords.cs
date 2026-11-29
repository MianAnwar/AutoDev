using System.Text.Json.Serialization;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

// Request and response records of IPolicyActivities (spec Sections 2.3 rows 9 and 21, 4.6, 8.3, 8.4).
// Policy is deny by default; every decision carries the policy release version and a decision ID for the ledger.
namespace AutoDev.Contracts.Activities;

/// <summary>Input of <c>EvaluateRoutingPolicy</c>.</summary>
public sealed record RoutingPolicyRequest(ArtifactScope Scope, ArtifactRef BriefRef, ChannelRef Channel, ArtifactRef? SafetyFlagsRef = null, bool Synthetic = false);

/// <summary>Result of <c>EvaluateRoutingPolicy</c> (<c>policy.routing</c>): eligibility, autonomy, owners and channels.</summary>
public sealed record RoutingDecision
{
    public required ArtifactRef Ref { get; init; }

    public required bool InScope { get; init; }

    public required AutonomyLevel Autonomy { get; init; }

    public required string PolicyVersion { get; init; }

    public required string PolicyDecisionId { get; init; }

    /// <summary>OutOfScope: a stable code, for example <c>repo_not_allowlisted</c> or <c>divested_lob</c>.</summary>
    public string? OutOfScopeReason { get; init; }

    /// <summary>Where to send out-of-scope requests (a team handle from the service catalog).</summary>
    public string? OwningTeamPointer { get; init; }

    public RepoId? Repo { get; init; }

    /// <summary>From the service catalog only, never from the report.</summary>
    public string? BaseBranch { get; init; }

    public string? Component { get; init; }

    /// <summary>ALPHA, BETA, GAMMA, DELTA, EPSILON or ZETA.</summary>
    public IReadOnlyList<string> Lobs { get; init; } = [];

    public string? Team { get; init; }

    public string? CaseOwnerOid { get; init; }

    public string? TriageOwnerOid { get; init; }

    public string? JiraProject { get; init; }

    /// <summary>Set by the model or the keyword heuristics; no model output can clear it.</summary>
    public bool SecuritySensitive { get; init; }

    public ChannelRef? AppSecChannel { get; init; }

    /// <summary><c>#autodev-shadow</c> for L0.</summary>
    public ChannelRef? ShadowChannel { get; init; }

    /// <summary>
    /// The bot organization that owns the repo's fork (<c>ssi-autodev</c>, Section 8.6), from the routing policy.
    /// Null when the policy names none; only Local mode may then fall back to a naming convention.
    /// </summary>
    public string? ForkOwner { get; init; }
}

/// <summary>What <c>EvaluateRiskPolicy</c> evaluates: the plan, or the actual changeset during verification.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RiskSubject>))]
public enum RiskSubject
{
    Plan,
    Changeset,
}

/// <summary>Input of <c>EvaluateRiskPolicy</c>.</summary>
/// <param name="TargetRef"><c>plan.options</c> (with <paramref name="OptionId"/>) or <c>impl.changeset</c>.</param>
/// <param name="InjectionFlagged">LLM flags can raise the tier, never lower it.</param>
/// <param name="ApprovedOptionRef">Changeset evaluation: the approved <c>plan.options</c>, whose <c>contractChanges</c> list
/// the public contract changes the changeset may make (<c>RiskDecision.UnlistedContractChange</c>).</param>
public sealed record RiskPolicyRequest(
    ArtifactScope Scope,
    RiskSubject Subject,
    ArtifactRef TargetRef,
    RepoPin Pin,
    CaseKind Kind,
    string? OptionId = null,
    bool InjectionFlagged = false,
    RiskTier? ApprovedTier = null,
    IReadOnlyList<string>? ApprovedScope = null,
    int? EstimatedLines = null,
    ArtifactRef? ApprovedOptionRef = null);

/// <summary>Result of <c>EvaluateRiskPolicy</c> (<c>plan.risk</c>): tier, approvers and caps (Section 8.4).</summary>
public sealed record RiskDecision
{
    public required ArtifactRef Ref { get; init; }

    public required RiskTier Tier { get; init; }

    public ChangeClass Class { get; init; } = ChangeClass.General;

    public int Quorum { get; init; } = 1;

    public IReadOnlyList<ActorRole> RequiredRoles { get; init; } = [];

    public IReadOnlyList<RoleSlot> RoleSlots { get; init; } = [];

    /// <summary>Every High-tier gate.</summary>
    public bool RequiresStepUp { get; init; }

    /// <summary>High tier: portal only.</summary>
    public bool PortalOnly { get; init; }

    /// <summary>Per-case cap: Low $25, Medium $40, High $60.</summary>
    public decimal CaseCapUsd { get; init; }

    /// <summary>Diff cap: Low 50 lines, Medium 400, High the plan estimate plus 25%.</summary>
    public int DiffLineCap { get; init; }

    /// <summary>Changeset evaluation: the actual diff size.</summary>
    public int DiffLines { get; init; }

    public IReadOnlyList<string> OutOfScopePaths { get; init; } = [];

    public IReadOnlyList<string> ProtectedPathHits { get; init; } = [];

    /// <summary>Changeset evaluation: a public contract change not listed in the option's <c>contractChanges</c>.</summary>
    public bool UnlistedContractChange { get; init; }

    public bool ExceedsApprovedTier { get; init; }

    public bool ExceedsLineCap { get; init; }

    /// <summary>Approval validity: 7 days for Low and Medium, 3 days for High.</summary>
    public TimeSpan ApprovalValidity { get; init; }

    public required string PolicyVersion { get; init; }

    public required string PolicyDecisionId { get; init; }

    /// <summary>True when verification must return <c>ScopeViolation</c>.</summary>
    public bool IsScopeViolation() => OutOfScopePaths.Count > 0 || ExceedsApprovedTier || ExceedsLineCap || UnlistedContractChange;
}

/// <summary>Input of <c>SnapshotEligibleApprovers</c>: CODEOWNERS of the scoped paths intersected with the approver group.</summary>
public sealed record ApproverSnapshotRequest(ArtifactScope Scope, RepoId Repo, IReadOnlyList<string> ScopePaths, string Team, string RequesterOid, string CaseOwnerOid);

/// <summary>Result of <c>SnapshotEligibleApprovers</c>. No eligible approver routes to the EM, who can reassign.</summary>
public sealed record ApproverSnapshot(IReadOnlyDictionary<string, IReadOnlyList<ActorRole>> Eligible, string? EngineeringManagerOid, string PolicyVersion);

/// <summary>
/// Input of <c>SnapshotGateSpec</c>: everything the gate needs so later validation is deterministic (Section 4.6). The
/// activity adds the eligible approvers, ladder, calendar, expiry and trusted keys.
/// </summary>
public sealed record GateSpecRequest
{
    /// <summary><c>case/{caseId}/gate/{n}</c>.</summary>
    public required string GateId { get; init; }

    public required string CaseId { get; init; }

    public required string Tenant { get; init; }

    public required GateKind Kind { get; init; }

    /// <summary>From <c>Workflow.NewGuid()</c>.</summary>
    public required string Nonce { get; init; }

    public required ChannelRef Channel { get; init; }

    public required string RequesterOid { get; init; }

    public required string CaseOwnerOid { get; init; }

    public required DateTimeOffset OpenedAt { get; init; }

    public required IReadOnlyList<DecisionKind> AllowedDecisions { get; init; }

    public ArtifactRef? Subject { get; init; }

    public int PlanVersion { get; init; }

    public string? PlanSha256 { get; init; }

    public string? BaseSha { get; init; }

    public RiskDecision? Risk { get; init; }

    public RepoId? Repo { get; init; }

    public IReadOnlyList<string> ScopePaths { get; init; } = [];

    public bool SecuritySensitive { get; init; }

    public CaseKind? CaseKind { get; init; }

    public IReadOnlyList<string> PriorApproverOids { get; init; } = [];

    public BudgetRequestInfo? Budget { get; init; }

    public ArtifactRef? OverlapRef { get; init; }

    public ArtifactRef? QuarantineRef { get; init; }
}

/// <summary>When <c>ValidateChangeset</c> runs: in verification, and again in publish on the exact artifact.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ValidationStage>))]
public enum ValidationStage
{
    Verification,
    Publish,
}

/// <summary>Input of <c>ValidateChangeset</c> (Section 5.3): the authoritative check; the PEP is only an early warning.</summary>
public sealed record ChangesetValidationRequest(
    ArtifactScope Scope,
    ArtifactRef ChangesetRef,
    RepoPin Pin,
    IReadOnlyList<string> ApprovedScope,
    IReadOnlyList<string> NewFiles,
    IReadOnlyList<string> PlannedDependencies,
    ValidationStage Stage,
    IReadOnlyList<string>? AllowedModeChanges = null);

/// <summary>One rejected path (codes in <see cref="ChangesetViolationCodes"/>).</summary>
public sealed record ChangesetViolation(string Code, string Path);

/// <summary>Result of <c>ValidateChangeset</c>.</summary>
public sealed record ChangesetValidation(bool Valid, IReadOnlyList<ChangesetViolation> Violations, int FilesChanged, int DiffLines, ArtifactRef? ReportRef = null);

/// <summary>Rejection codes of <c>ValidateChangeset</c> (Section 5.3).</summary>
public static class ChangesetViolationCodes
{
    public const string Symlink = "symlink";
    public const string Gitlink = "gitlink";
    public const string Gitmodules = "gitmodules";
    public const string ModeChange = "mode_change";
    public const string Binary = "binary";
    public const string Lfs = "lfs";
    public const string FileTooLarge = "file_too_large";
    public const string BidiUnicode = "bidi_unicode";
    public const string InvisibleUnicode = "invisible_unicode";
    public const string MixedScriptIdentifier = "mixed_script_identifier";
    public const string OutOfScope = "out_of_scope";
    public const string ProtectedPath = "protected_path";
    public const string UnplannedDependency = "unplanned_dependency";
}
