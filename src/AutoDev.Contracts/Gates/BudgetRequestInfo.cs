namespace AutoDev.Contracts.Gates;

/// <summary>What a BudgetExtension gate shows (spec Section 10.10): spend so far, the next-step estimate and the increment.</summary>
public sealed record BudgetRequestInfo(decimal SpentUsd, decimal NextStepEstimateUsd, decimal RequestedIncrementUsd, decimal TierCapUsd, decimal CurrentCapUsd)
{
    /// <summary>Above 2 times the tier cap the EM must approve.</summary>
    public bool NeedsEngineeringManager(decimal newCapUsd) => newCapUsd > 2 * TierCapUsd;
}
