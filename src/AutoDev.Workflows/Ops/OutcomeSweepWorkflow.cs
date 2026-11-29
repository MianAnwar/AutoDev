using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Ops;

/// <summary>Daily (spec Section 4.2): the 14-day revert watch, which writes <c>outcome.metrics</c>.</summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class OutcomeSweepWorkflow
{
    /// <summary>Collects the outcome metrics of one tenant.</summary>
    [WorkflowRun]
    public Task<OutcomeSweepResult> RunAsync(OpsInput input)
    {
        OutcomeSweepRequest request = new(input.Tenant, Workflow.UtcNow);
        return Workflow.ExecuteActivityAsync((IOpsActivities a) => a.CollectOutcomeMetricsAsync(request), ActivityOptionsCatalog.OpsBatch);
    }
}
