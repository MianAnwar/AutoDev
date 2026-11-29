using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Ops;

/// <summary>
/// Daily per tenant (spec Section 10.10), with its activities on <c>autodev.finops</c>: compares the cost ledger with the
/// Claude cost report for the previous UTC day; drift over 5% alerts. The gateway-side ledger stays the source of truth.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class CostReconciliationWorkflow
{
    /// <summary>Reconciles yesterday (UTC) for one tenant.</summary>
    [WorkflowRun]
    public async Task<CostReconciliation> RunAsync(OpsInput input)
    {
        DateOnly day = DateOnly.FromDateTime(Workflow.UtcNow).AddDays(-1);
        CostReportRequest reportRequest = new(input.Tenant, day);
        CostReport report = await Workflow.ExecuteActivityAsync((IFinOpsActivities a) => a.FetchClaudeCostReportAsync(reportRequest), ActivityOptionsCatalog.FinOps);
        CostReconciliationRequest reconcile = new(input.Tenant, day, report);
        return await Workflow.ExecuteActivityAsync((IFinOpsActivities a) => a.ReconcileCostLedgerAsync(reconcile), ActivityOptionsCatalog.FinOps);
    }
}
