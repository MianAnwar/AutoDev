namespace AutoDev.Data.Budget;

/// <summary>An open reservation; commit it with the actual cost or release it.</summary>
public sealed record BudgetHold(string HoldId, string Tenant, string CaseId, string Step, decimal ReservedUsd, DateOnly Day, DateTimeOffset CreatedAt);
