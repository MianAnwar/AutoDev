using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Workflows.Ops;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Client;

namespace AutoDev.Workflows.Tests.Scenarios;

/// <summary>The Temporal Schedule workflows of spec Section 4.2 run their activities.</summary>
public sealed class OperationsTests
{
    [Fact]
    public async Task Every_operations_workflow_runs_its_activities()
    {
        await using CaseHarness h = await CaseHarness.StartAsync();
        OpsInput input = new(TestData.Tenant, DryRun: true);
        WorkflowOptions Options(string id) => new($"{id}-{Guid.NewGuid():N}", TaskQueues.Phases);

        Assert.Equal(0, await h.Client.ExecuteWorkflowAsync((OpsSweeperWorkflow wf) => wf.RunAsync(input), Options(WorkflowIds.Schedules.OpsSweeper)));
        Assert.Equal(2, (await h.Client.ExecuteWorkflowAsync((SyntheticProbeWorkflow wf) => wf.RunAsync(input), Options(WorkflowIds.Schedules.SyntheticProbe))).Count);
        Assert.Equal(4, (await h.Client.ExecuteWorkflowAsync((OutcomeSweepWorkflow wf) => wf.RunAsync(input), Options(WorkflowIds.Schedules.OutcomeSweep))).CasesChecked);
        Assert.Equal(0, (await h.Client.ExecuteWorkflowAsync((OutboundPhiSweepWorkflow wf) => wf.RunAsync(input), Options(WorkflowIds.Schedules.OutboundPhiSweep))).Hits);
        Assert.False((await h.Client.ExecuteWorkflowAsync((CostReconciliationWorkflow wf) => wf.RunAsync(input),
            Options(WorkflowIds.Schedules.CostReconciliation(TestData.Tenant)))).AlertRaised);
        Assert.Equal(1, (await h.Client.ExecuteWorkflowAsync((RetentionWorkflow wf) => wf.RunAsync(input), Options(WorkflowIds.Schedules.Retention))).ArtifactsPurged);

        Assert.True(h.Scenario.Inputs<RetentionRequest>(nameof(FakeActivities.ApplyRetentionAsync)).Single().DryRun);
        Assert.Equal(2, h.Scenario.Count(nameof(FakeActivities.RunSyntheticProbeAsync)));
        Assert.Equal(1, h.Scenario.Count(nameof(FakeActivities.FindCasesNeedingAttentionAsync)));
    }
}
