using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Ops;

/// <summary>
/// Nightly (spec Sections 4.2 and 8.7): re-scans everything AutoDev posted in the last day. A hit is
/// <c>phi.egressed</c>: the activity opens an incident, pages P1 and trips K2 for that repo or channel.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class OutboundPhiSweepWorkflow
{
    /// <summary>The window each nightly run re-scans (overlapping the previous run by an hour).</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(25);

    /// <summary>Sweeps one tenant.</summary>
    [WorkflowRun]
    public Task<PhiSweepResult> RunAsync(OpsInput input)
    {
        DateTimeOffset now = Workflow.UtcNow;
        PhiSweepRequest request = new(input.Tenant, now - Window, now);
        return Workflow.ExecuteActivityAsync((IOpsActivities a) => a.SweepOutboundPhiAsync(request), ActivityOptionsCatalog.OpsBatch);
    }
}
