using AutoDev.Contracts.Activities;

namespace AutoDev.Data.Budget;

/// <summary>A tenant's spend for one UTC day against its daily budget (spec Section 10.10).</summary>
public sealed record TenantDailySpend(string Tenant, DateOnly Day, decimal DailyBudgetUsd, decimal CommittedUsd, decimal ReservedUsd)
{
    /// <summary>Committed plus reserved, as a fraction of the budget.</summary>
    public decimal Utilization() => DailyBudgetUsd <= 0 ? 1m : (CommittedUsd + ReservedUsd) / DailyBudgetUsd;

    /// <summary>Normal below 90%, triage-only from 90%, agents paused from 100%, exhausted from 110%.</summary>
    public TenantBudgetState State() => Utilization() switch
    {
        >= 1.10m => TenantBudgetState.Exhausted,
        >= 1.00m => TenantBudgetState.AgentsPaused,
        >= 0.90m => TenantBudgetState.TriageOnly,
        _ => TenantBudgetState.Normal,
    };
}
