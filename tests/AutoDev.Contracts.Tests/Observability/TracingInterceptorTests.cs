using System.Diagnostics;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Tests.Temporal;
using AutoDev.Observability;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Temporalio.Activities;
using Temporalio.Client;
using Temporalio.Extensions.OpenTelemetry;
using Temporalio.Testing;
using Temporalio.Worker;
using Temporalio.Workflows;

namespace AutoDev.Contracts.Tests.Observability;

/// <summary>
/// One trace per phase run (spec Sections 7.2 and D17): a phase child's RunWorkflow span is a new root linked to the
/// case context, workflow and activity spans carry <c>autodev.case_id</c>, and the case keeps its own trace.
/// </summary>
[Collection(TemporalCollection.Name)]
public sealed class TracingInterceptorTests(TemporalFixture temporal)
{
    private const string CaseId = "AD-2026-000042";

    [Fact]
    public async Task Each_phase_run_is_its_own_trace_linked_to_the_case()
    {
        WorkflowEnvironment env = await temporal.GetEnvironmentAsync();
        var spans = new List<Activity>();
        using TracerProvider tracer = Sdk.CreateTracerProviderBuilder()
            .AddSource(TracingInterceptor.ClientSource.Name, TracingInterceptor.WorkflowsSource.Name, TracingInterceptor.ActivitiesSource.Name)
            .AddProcessor(new CaseLinkProcessor())
            .AddProcessor(new Collect(spans))
            .Build()!;

        var interceptor = new AutoDevTracingInterceptor();
        var client = new TemporalClient(env.Client.Connection, new TemporalClientOptions { Namespace = env.Client.Options.Namespace, Interceptors = [interceptor] });
        string queue = "trace-" + Guid.NewGuid().ToString("N");
        using var worker = new TemporalWorker(client, new TemporalWorkerOptions(queue)
            .AddWorkflow<FakeCaseWorkflow>().AddWorkflow<FakeIntakeWorkflow>().AddWorkflow<FakePlanningWorkflow>().AddAllActivities(new PhaseActivities()));

        await worker.ExecuteAsync(() => client.ExecuteWorkflowAsync((FakeCaseWorkflow wf) => wf.RunAsync(queue),
            new WorkflowOptions($"case/{CaseId}", queue)), TestContext.Current.CancellationToken);
        tracer.ForceFlush();

        Activity caseRun = Single(spans, "RunWorkflow:CaseWorkflow");
        Activity intakeRun = Single(spans, "RunWorkflow:IntakeWorkflow");
        Activity planRun = Single(spans, "RunWorkflow:PlanningWorkflow");
        Activity intakeActivity = Single(spans, "RunActivity:Classify");

        Assert.NotEqual(caseRun.TraceId, intakeRun.TraceId);
        Assert.NotEqual(caseRun.TraceId, planRun.TraceId);
        Assert.NotEqual(intakeRun.TraceId, planRun.TraceId);
        Assert.Equal(intakeRun.TraceId, intakeActivity.TraceId);
        Assert.Contains(intakeRun.Links, l => l.Context.TraceId == caseRun.TraceId);
        Assert.Null(intakeRun.GetTagItem(AutoDevTracingInterceptor.CaseLinkTag));
        Assert.All(new[] { caseRun, intakeRun, planRun, intakeActivity }, s => Assert.Equal(CaseId, s.GetTagItem(TelemetryAttributes.CaseId)));
        Assert.Equal(caseRun.TraceId, Single(spans, "StartChildWorkflow:IntakeWorkflow").TraceId);
    }

    private static Activity Single(List<Activity> spans, string name)
    {
        lock (spans) return Assert.Single(spans, s => s.OperationName == name || s.DisplayName == name);
    }

    [Workflow("CaseWorkflow")]
    public sealed class FakeCaseWorkflow
    {
        [WorkflowRun]
        public async Task RunAsync(string queue)
        {
            var intake = new ChildWorkflowOptions { Id = WorkflowIds.Phase(CaseId, PhaseKind.Intake, 1), TaskQueue = queue, ParentClosePolicy = ParentClosePolicy.RequestCancel };
            await Workflow.ExecuteChildWorkflowAsync((FakeIntakeWorkflow wf) => wf.RunAsync(queue), intake);
            var plan = new ChildWorkflowOptions { Id = WorkflowIds.Phase(CaseId, PhaseKind.Plan, 1), TaskQueue = queue, ParentClosePolicy = ParentClosePolicy.RequestCancel };
            await Workflow.ExecuteChildWorkflowAsync((FakePlanningWorkflow wf) => wf.RunAsync(), plan);
        }
    }

    [Workflow("IntakeWorkflow")]
    public sealed class FakeIntakeWorkflow
    {
        [WorkflowRun]
        public Task<string> RunAsync(string queue) => Workflow.ExecuteActivityAsync(
            (PhaseActivities a) => a.ClassifyAsync(), new ActivityOptions { TaskQueue = queue, StartToCloseTimeout = TimeSpan.FromSeconds(30) });
    }

    [Workflow("PlanningWorkflow")]
    public sealed class FakePlanningWorkflow
    {
        [WorkflowRun]
        public Task RunAsync() => Task.CompletedTask;
    }

    public sealed class PhaseActivities
    {
        [Activity("Classify")]
        public Task<string> ClassifyAsync() => Task.FromResult("bug");
    }

    private sealed class Collect(List<Activity> spans) : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity data)
        {
            lock (spans) spans.Add(data);
        }
    }
}
