using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Cases;

public sealed partial record CaseState
{
    /// <summary>
    /// The projected-spend check before a phase (Section 10.10): spent plus the next step's estimate over the cap moves
    /// the case to AwaitingBudgetApproval. Before a tier sets the cap (cap 0) there is nothing to check.
    /// </summary>
    public BudgetWaitRequired? ProjectedOverCap()
    {
        if (Data.CaseCapUsd <= 0 || Name is not (CaseStateName.Investigating or CaseStateName.Planning or CaseStateName.Implementing
                or CaseStateName.Verifying or CaseStateName.Revising))
            return null;
        PhaseKind phase = PhaseOf(Name, Data.RevisionStep)!.Value;
        decimal estimate = PhaseEstimates.For(phase, Data.Mode);
        return Data.SpentUsd + estimate > Data.CaseCapUsd ? new BudgetWaitRequired(estimate) : null;
    }
}
