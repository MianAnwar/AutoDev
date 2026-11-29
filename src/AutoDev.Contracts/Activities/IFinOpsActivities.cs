using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// Cost reconciliation and Claude key rotation on <c>autodev.finops</c> (spec Section 10.10). The only holder of the
/// Admin API key (separate vault, PIM-gated, every use ledgered).
/// </summary>
[ActivityInterface(TaskQueues.FinOps, ImplementingGroups.Integrations)]
public interface IFinOpsActivities
{
    /// <summary>Reads the day's billed cost (analytics API beta, or the legacy cost report fallback).</summary>
    [Activity(ActivityNames.FetchClaudeCostReport)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.FinOps), "read-only")]
    Task<CostReport> FetchClaudeCostReportAsync(CostReportRequest request);

    /// <summary>Compares the cost ledger with the bill; corrects uncommitted reservations; alerts over 5% drift.</summary>
    [Activity(ActivityNames.ReconcileCostLedger)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.FinOps), "(tenant, day) reconciled once; corrections keyed by entry")]
    Task<CostReconciliation> ReconcileCostLedgerAsync(CostReconciliationRequest request);

    /// <summary>Rotates the workspace inference key with an overlap period.</summary>
    [Activity(ActivityNames.RotateClaudeApiKey)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.FinOps), "(tenant, workspace, rotation window)")]
    Task<KeyRotationResult> RotateClaudeApiKeyAsync(KeyRotationRequest request);
}
