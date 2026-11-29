namespace AutoDev.Activities.FinOps;

/// <summary>The reconciliation math of spec Section 10.10: drift between the gateway-side ledger (the source of truth) and the bill.</summary>
public static class CostReconciler
{
    /// <summary>
    /// The absolute drift as a percentage of the bill, rounded to 2 decimals. With no bill, any ledger spend is 100% drift
    /// and none is 0%.
    /// </summary>
    public static decimal DriftPercent(decimal ledgerUsd, decimal billedUsd) =>
        billedUsd == 0 ? (ledgerUsd == 0 ? 0 : 100) : Math.Round(Math.Abs(ledgerUsd - billedUsd) / billedUsd * 100m, 2, MidpointRounding.AwayFromZero);

    /// <summary>True when the drift is above the alert threshold (5% by default).</summary>
    public static bool ShouldAlert(decimal driftPercent, decimal thresholdPercent) => driftPercent > thresholdPercent;
}
