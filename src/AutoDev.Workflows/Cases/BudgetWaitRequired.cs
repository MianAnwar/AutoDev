namespace AutoDev.Workflows.Cases;

/// <summary>Projected case spend (spent plus the next step's estimate) exceeds the cap (spec Section 10.10).</summary>
public sealed record BudgetWaitRequired(decimal EstimateUsd);
