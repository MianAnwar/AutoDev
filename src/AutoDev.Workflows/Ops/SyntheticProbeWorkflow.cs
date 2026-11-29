using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Ops;

/// <summary>
/// Every 30 min through Slack and Teams (spec Section 4.2): a canned request with SQL and script fragments in an
/// allowlisted probe channel, so a WAF block shows up. Probe rows carry <c>synthetic=true</c> and stop after triage.
/// </summary>
[Workflow(VersioningBehavior = Temporalio.Common.VersioningBehavior.Pinned)]
public sealed class SyntheticProbeWorkflow
{
    /// <summary>Runs one probe per platform.</summary>
    [WorkflowRun]
    public async Task<IReadOnlyList<ProbeResult>> RunAsync(OpsInput input)
    {
        var results = new List<ProbeResult>();
        foreach (ChatPlatform platform in new[] { ChatPlatform.Slack, ChatPlatform.Teams })
        {
            ProbeRequest request = new(platform, $"probe-{platform.ToString().ToLowerInvariant()}-{((DateTimeOffset)Workflow.UtcNow).ToUnixTimeSeconds()}", Workflow.UtcNow);
            results.Add(await Workflow.ExecuteActivityAsync((IOpsActivities a) => a.RunSyntheticProbeAsync(request), ActivityOptionsCatalog.OpsBatch));
        }
        return results;
    }
}
