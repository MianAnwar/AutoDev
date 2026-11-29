using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;
using Temporalio.Extensions.Hosting;
using Temporalio.Testing;
using Temporalio.Worker;
using Temporalio.Workflows;

namespace AutoDev.Contracts.Tests.Temporal;

/// <summary>
/// Proves the activity-contract pattern on Temporalio 1.22: a workflow calls an activity through a lambda on an
/// interface method carrying [Activity], and the worker registers an implementation by the interface type, without
/// repeating attributes on the class. Both the plain and the DI (hosting) registration paths are exercised.
/// </summary>
[Collection(TemporalCollection.Name)]
public sealed class InterfaceActivityTests(TemporalFixture temporal)
{
    [Fact]
    public async Task Interface_activity_runs_when_registered_by_interface_type()
    {
        WorkflowEnvironment env = await temporal.GetEnvironmentAsync();
        var activities = new FakeRepoActivities();
        string queue = TaskQueues.Integrations + "-" + Guid.NewGuid().ToString("N");
        using var worker = new TemporalWorker(env.Client, new TemporalWorkerOptions(queue)
            .AddWorkflow<DriftProbeWorkflow>()
            .AddAllActivities(typeof(IRepoActivities), activities));

        DriftResult result = await worker.ExecuteAsync(() => env.Client.ExecuteWorkflowAsync(
            (DriftProbeWorkflow wf) => wf.RunAsync(queue),
            new WorkflowOptions($"probe-{Guid.NewGuid():N}", queue)), TestContext.Current.CancellationToken);

        Assert.True(result.Drifted);
        Assert.Equal(["src/Pay.cs"], result.ChangedScopedPaths);
        Assert.Equal(1, activities.Calls);
    }

    [Fact]
    public async Task Interface_activity_runs_through_the_hosting_DI_definitions()
    {
        WorkflowEnvironment env = await temporal.GetEnvironmentAsync();
        var services = new ServiceCollection();
        services.AddScoped<IRepoActivities, FakeRepoActivities>();
        await using ServiceProvider provider = services.BuildServiceProvider();
        string queue = TaskQueues.Integrations + "-" + Guid.NewGuid().ToString("N");
        var options = new TemporalWorkerOptions(queue).AddWorkflow<DriftProbeWorkflow>();
        foreach (var definition in provider.CreateTemporalActivityDefinitions(typeof(IRepoActivities))) options.AddActivity(definition);
        using var worker = new TemporalWorker(env.Client, options);

        DriftResult result = await worker.ExecuteAsync(() => env.Client.ExecuteWorkflowAsync(
            (DriftProbeWorkflow wf) => wf.RunAsync(queue),
            new WorkflowOptions($"probe-{Guid.NewGuid():N}", queue)), TestContext.Current.CancellationToken);

        Assert.True(result.Drifted);
        Assert.Equal(ActivityNames.CheckBaseDrift, provider.CreateTemporalActivityDefinitions(typeof(IRepoActivities))
            .Single(d => d.Name == ActivityNames.CheckBaseDrift).Name);
    }

    [Workflow]
    public sealed class DriftProbeWorkflow
    {
        [WorkflowRun]
        public async Task<DriftResult> RunAsync(string queue)
        {
            var pin = new RepoPin(new RepoId("ssi", "timekeeping-api"), "main", "abc123", Workflow.UtcNow);
            var request = new DriftCheckRequest(pin, ["src/Pay.cs"]);
            var options = ActivityOptionsCatalog.Integrations;
            options.TaskQueue = queue;                                      // isolate this test's worker
            return await Workflow.ExecuteActivityAsync((IRepoActivities a) => a.CheckBaseDriftAsync(request), options);
        }
    }

    private sealed class FakeRepoActivities : IRepoActivities
    {
        public int Calls { get; private set; }

        public Task<DriftResult> CheckBaseDriftAsync(DriftCheckRequest request)
        {
            Calls++;
            return Task.FromResult(new DriftResult(true, "def456", request.ScopePaths, request.Pin with { BaseSha = "def456" }));
        }

        public Task RequestRepoLeaseAsync(Coordination.LeaseRequest request) => throw new NotSupportedException();

        public Task ReleaseRepoLeaseAsync(Coordination.LeaseRelease release) => throw new NotSupportedException();

        public Task<LeaseValidity> CheckRepoLeaseAsync(LeaseValidityRequest request) => throw new NotSupportedException();

        public Task<RepoLease> SignLeaseGrantAsync(RepoLease grant) => throw new NotSupportedException();

        public Task<LeaseLost> SignLeaseLostAsync(LeaseLost lost) => throw new NotSupportedException();
    }
}
