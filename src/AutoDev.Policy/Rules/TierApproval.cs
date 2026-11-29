using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Rules;

/// <summary>One row of the Section 8.4 approval matrix.</summary>
public sealed class TierApproval
{
    public int Quorum { get; set; } = 1;

    /// <summary>Distinct-person slots; each lists the roles that can fill it.</summary>
    public List<List<ActorRole>> RoleSlots { get; set; } = [];

    /// <summary>Change classes whose requester may approve (docs-only and tests-only at Low).</summary>
    public List<ChangeClass> RequesterMayApprove { get; set; } = [];

    public bool StepUp { get; set; }

    public bool PortalOnly { get; set; }

    public double ExpiryBusinessDays { get; set; } = 5;

    public int ApprovalValidityDays { get; set; } = 7;

    public List<LadderRule> Ladder { get; set; } = [];
}
