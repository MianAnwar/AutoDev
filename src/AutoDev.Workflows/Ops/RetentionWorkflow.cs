using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Ops;

/// <summary>
/// Daily (spec Sections 4.2 and 6.4): purges expired artifacts, blob versions and soft-deleted blobs, keeps WORM items
/// and legal holds, reports <c>autodev/*</c> branches with no PR, and lists branches with no open PR after 30 days for
/// owner-approved cleanup.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class RetentionWorkflow
{
    /// <summary>Applies retention for one tenant.</summary>
    [WorkflowRun]
    public Task<RetentionReport> RunAsync(OpsInput input)
    {
        RetentionRequest request = new(input.Tenant, Workflow.UtcNow, input.DryRun);
        return Workflow.ExecuteActivityAsync((IOpsActivities a) => a.ApplyRetentionAsync(request), ActivityOptionsCatalog.OpsBatch);
    }
}
