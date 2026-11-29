using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Policy.Rules;

namespace AutoDev.Policy.Evaluation;

/// <summary>Who must approve and how (spec Section 8.4): quorum, distinct-person role slots, step-up and channel.</summary>
/// <param name="ExpiryBusinessDays">Gate expiry in business days (converted with the snapshotted calendar).</param>
public sealed record ApprovalRequirement(
    int Quorum,
    IReadOnlyList<RoleSlot> RoleSlots,
    bool ExcludeRequester,
    bool StepUp,
    bool PortalOnly,
    double ExpiryBusinessDays,
    TimeSpan ApprovalValidity,
    IReadOnlyList<LadderRule> Ladder)
{
    /// <summary>The union of roles that may decide.</summary>
    public IReadOnlyList<ActorRole> RequiredRoles() => RoleSlots.SelectMany(s => s.AnyOf).Distinct().ToList();

    /// <summary>No approval possible: Restricted is ProposalOnly.</summary>
    public static ApprovalRequirement ProposalOnly { get; } = new(0, [], true, true, true, 0, TimeSpan.Zero, []);
}
