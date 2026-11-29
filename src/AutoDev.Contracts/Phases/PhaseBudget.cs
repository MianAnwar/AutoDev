using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Phases;

/// <summary>
/// Run caps for one phase attempt (spec Sections 4.2 and 4.7). The phase returns <c>Incomplete</c> at
/// <see cref="SoftDeadline"/> and passes the remaining time to its activities as <c>ScheduleToCloseTimeout</c>.
/// </summary>
/// <param name="CaseCapUsd">The per-case cap (tier cap, or the extended cap after a BudgetExtension).</param>
/// <param name="CaseSpentUsd">Spend so far when the phase started.</param>
/// <param name="Effort">The agent effort for this attempt (Implementer: medium, high, then xhigh).</param>
public sealed record PhaseBudget(TimeSpan SoftDeadline, decimal CaseCapUsd, decimal CaseSpentUsd, Effort? Effort = null)
{
    /// <summary>The default budget for <paramref name="phase"/>: its soft deadline and the given case cap.</summary>
    public static PhaseBudget For(PhaseKind phase, decimal caseCapUsd, decimal caseSpentUsd, Effort? effort = null) =>
        new(phase.SoftDeadline(), caseCapUsd, caseSpentUsd, effort);

    /// <summary>Dollars left under the case cap.</summary>
    public decimal RemainingCaseUsd() => Math.Max(0, CaseCapUsd - CaseSpentUsd);
}
