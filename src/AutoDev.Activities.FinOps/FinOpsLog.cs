using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Activities.FinOps;

/// <summary>Source-generated FinOps log events (range 9000 to 9499). Amounts and codes only; never the key.</summary>
internal static partial class FinOpsLog
{
    [LoggerMessage(EventId = LogEvents.FinOps.CostReconciled, EventName = "finops.cost_reconciled", Level = LogLevel.Information,
        Message = "Tenant {Tenant} {Day}: ledger {LedgerUsd} USD, billed {BilledUsd} USD, drift {DriftPercent}%")]
    public static partial void CostReconciled(this ILogger logger, string tenant, DateOnly day, decimal ledgerUsd, decimal billedUsd, decimal driftPercent);

    [LoggerMessage(EventId = 9001, EventName = "finops.drift_alert", Level = LogLevel.Error,
        Message = "Cost drift {DriftPercent}% for tenant {Tenant} on {Day} is over the alert threshold")]
    public static partial void DriftAlert(this ILogger logger, string tenant, DateOnly day, decimal driftPercent);

    [LoggerMessage(EventId = 9002, EventName = "finops.admin_key_used", Level = LogLevel.Information,
        Message = "Admin key used for {Purpose} on tenant {Tenant}")]
    public static partial void AdminKeyUsed(this ILogger logger, string tenant, string purpose);
}
