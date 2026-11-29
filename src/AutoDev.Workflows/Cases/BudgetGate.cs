using AutoDev.Contracts.Gates;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// The case's BudgetExtension gate (spec Section 10.10, review finding SEC-4): recorded when it opens, with its approved
/// decision once it closes. <c>AdjustBudget</c> applies only this gate's approved cap, from the tokens of its nonce, by the
/// case owner or one of its snapshotted engineering managers.
/// </summary>
/// <param name="EngineeringManagerOids">The gate snapshot's <see cref="GateSpec.EngineeringManagerOids"/>.</param>
/// <param name="TierCapUsd">The tier cap the gate showed; above 2 times it the engineering manager must approve.</param>
/// <param name="ApprovedCapUsd">The new cap of the gate's approving decision (<c>GateDecision.NewCapUsd</c>), once approved.</param>
/// <param name="ApproverOid">Who approved it.</param>
public sealed record BudgetGate(
    string GateId,
    string Nonce,
    IReadOnlyList<string> EngineeringManagerOids,
    decimal TierCapUsd,
    decimal? ApprovedCapUsd = null,
    string? ApproverOid = null)
{
    /// <summary>Records the gate of <paramref name="spec"/>.</summary>
    public static BudgetGate Opened(GateSpec spec) =>
        new(spec.GateId, spec.Nonce, spec.EngineeringManagerOids, spec.Budget?.TierCapUsd ?? 0);

    /// <summary>
    /// True when a cap of <paramref name="capUsd"/> needs the engineering manager (above 2 times the tier cap); without a
    /// known tier cap it always does (fail closed).
    /// </summary>
    public bool NeedsEngineeringManager(decimal capUsd) => TierCapUsd <= 0 || capUsd > 2 * TierCapUsd;
}
