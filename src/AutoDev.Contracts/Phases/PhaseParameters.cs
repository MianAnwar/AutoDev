using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Phases;

/// <summary>
/// Scalar phase parameters that are not artifacts: mode, approved plan binding, scope and the PR being revised.
/// Every member is optional so each phase reads only what it needs.
/// </summary>
public sealed record PhaseParameters
{
    /// <summary>Investigation mode: bug, feature or shadow (L0).</summary>
    public InvestigationMode? Mode { get; init; }

    public CaseKind? Kind { get; init; }

    public bool SecuritySensitive { get; init; }

    public AutonomyLevel? Autonomy { get; init; }

    /// <summary>The routing decision from intake (repo, base branch, owners, channels).</summary>
    public RoutingDecision? Routing { get; init; }

    /// <summary>The injection flag from <c>content-safety-screen</c> raises the tier by one for any re-plan.</summary>
    public bool InjectionFlagged { get; init; }

    public int PlanVersion { get; init; }

    public string? PlanSha256 { get; init; }

    public string? ApprovedOptionId { get; init; }

    public RiskTier? ApprovedTier { get; init; }

    /// <summary>The approved scope as an explicit file list.</summary>
    public IReadOnlyList<string> ApprovedScope { get; init; } = [];

    public IReadOnlyList<string> NewFiles { get; init; } = [];

    /// <summary>New dependencies the approved plan lists (Implementer keeps mirror egress only then).</summary>
    public IReadOnlyList<string> PlannedDependencies { get; init; } = [];

    public IReadOnlyList<string> ApproverOids { get; init; } = [];

    public string? RequesterOid { get; init; }

    public string? CaseOwnerOid { get; init; }

    /// <summary>True for Revising passes and CI repairs, which update the existing PR.</summary>
    public bool IsRevision { get; init; }

    public int RevisionRound { get; init; }

    public PrRef? ExistingPr { get; init; }

    /// <summary>Publish re-checks this lease before pushing (Section 10.2).</summary>
    public RepoLease? Lease { get; init; }

    /// <summary>Learning: the case's terminal state.</summary>
    public CaseStateName? TerminalState { get; init; }

    /// <summary>Intake: the inbox refs of the messages to ingest (the first message, or clarification replies).</summary>
    public IReadOnlyList<InboxRef> InboxRefs { get; init; } = [];

    /// <summary>The requester's thread: routing input and the platform for later cards.</summary>
    public ChannelRef? Channel { get; init; }

    /// <summary>A synthetic probe case (Section 7.6): rows carry <c>synthetic=true</c> and the case never reaches Jira or GitHub.</summary>
    public bool Synthetic { get; init; }
}
