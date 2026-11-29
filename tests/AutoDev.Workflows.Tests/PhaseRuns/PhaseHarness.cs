using System.Linq.Expressions;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Activities;
using Temporalio.Api.Enums.V1;
using Temporalio.Api.OperatorService.V1;
using Temporalio.Client;
using Temporalio.Testing;
using Temporalio.Worker;

namespace AutoDev.Workflows.Tests.PhaseRuns;

/// <summary>
/// Runs one phase workflow directly (not as a child) on a time-skipping test server. Every activity is the
/// <see cref="FakeActivities"/> one, except where a test's <see cref="PhaseAnswers"/> answer first (a null answer falls back to
/// the fake). Calls are recorded in the scenario under the fake's method names. Time skips only while a test awaits a
/// workflow result.
/// </summary>
public sealed class PhaseHarness : IAsyncDisposable
{
    private static readonly TimeSpan PollFor = TimeSpan.FromSeconds(60);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _workers = [];

    private PhaseHarness(WorkflowEnvironment env, Scenario scenario)
    {
        Env = env;
        Scenario = scenario;
        Fakes = new FakeActivities(scenario);
    }

    public WorkflowEnvironment Env { get; }
    public Scenario Scenario { get; }
    public FakeActivities Fakes { get; }
    public ITemporalClient Client => Env.Client;

    /// <summary>Starts the server and the workers; <paramref name="answers"/> answers before the fakes.</summary>
    public static async Task<PhaseHarness> StartAsync(Action<PhaseAnswers>? answers = null, Scenario? scenario = null)
    {
        WorkflowEnvironment env = await WorkflowEnvironment.StartTimeSkippingAsync();
        var request = new AddSearchAttributesRequest { Namespace = env.Client.Options.Namespace };
        foreach (Temporalio.Common.SearchAttributeKey key in AutoDevSearchAttributes.All) request.SearchAttributes[key.Name] = key.ValueType;
        await env.Client.Connection.OperatorService.AddSearchAttributesAsync(request);

        var harness = new PhaseHarness(env, scenario ?? new Scenario());
        harness.Scenario.Client = env.Client;
        var answered = new PhaseAnswers();
        answers?.Invoke(answered);
        var phases = new TemporalWorkerOptions(TaskQueues.Phases);
        foreach (Type type in WorkflowSets.Phases) phases.AddWorkflow(type);
        var options = new List<TemporalWorkerOptions> { phases };
        foreach ((string queue, Type[] interfaces) in FakeActivities.ByQueue)
        {
            var activities = new TemporalWorkerOptions(queue);
            foreach (Type contract in interfaces)
            {
                foreach (ActivityDefinition definition in ActivityDefinition.CreateAll(contract, harness.Fakes))
                    activities.AddActivity(answered.Wrap(definition, harness.Scenario));
            }
            options.Add(activities);
        }
        foreach (TemporalWorkerOptions option in options)
        {
            var worker = new TemporalWorker(env.Client, option);
            harness._workers.Add(Task.Run(async () =>
            {
                using (worker)
                {
                    try
                    {
                        await worker.ExecuteAsync(harness._stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Shutting down at the end of the test.
                    }
                }
            }));
        }
        return harness;
    }

    /// <summary>The input of attempt 1 of <paramref name="phase"/> with the default budget.</summary>
    public async Task<PhaseInput> InputAsync(string caseId, PhaseKind phase, IReadOnlyList<ArtifactRef> inputs, PhaseParameters parameters, bool pinned = true)
    {
        DateTimeOffset now = await Env.GetCurrentTimeAsync();
        return new PhaseInput(TestData.Tenant, caseId, now, phase, 1, inputs, TestData.Ref(ArtifactTypes.CaseManifest, "config-snapshot"),
            pinned ? TestData.Pin(now) : null, PhaseBudget.For(phase, 40, 0), "first", parameters);
    }

    /// <summary>Starts a phase workflow at its child workflow ID on <c>autodev.phases</c>.</summary>
    public Task<WorkflowHandle<TWorkflow, TResult>> StartAsync<TWorkflow, TResult>(Expression<Func<TWorkflow, Task<TResult>>> run, PhaseInput input) =>
        Client.StartWorkflowAsync(run, new WorkflowOptions(input.WorkflowId(), TaskQueues.Phases));

    /// <summary>Runs a phase workflow to its result (time skips meanwhile).</summary>
    public async Task<TResult> RunAsync<TWorkflow, TResult>(Expression<Func<TWorkflow, Task<TResult>>> run, PhaseInput input) =>
        await (await StartAsync(run, input)).GetResultAsync();

    /// <summary>A repo lease shaped like the coordinator's grant.</summary>
    public static RepoLease Lease(DateTimeOffset at) =>
        new(WorkflowIds.RepoCoordinator(TestData.Repo), "lease-1", "token-1", "case/x", TestData.Scope, at, at.AddHours(6));

    /// <summary>Polls until <paramref name="done"/> holds (real time; server time does not move).</summary>
    public static async Task WaitUntilAsync(Func<bool> done, string what)
    {
        DateTime until = DateTime.UtcNow + PollFor;
        while (DateTime.UtcNow < until)
        {
            if (done()) return;
            await Task.Delay(20);
        }
        throw new TimeoutException($"Waiting for {what}");
    }

    /// <summary>Requests cancellation and waits until the workflow has handled it (a workflow task completed after it, or it closed).</summary>
    public static async Task CancelAndWaitAsync(WorkflowHandle handle)
    {
        await handle.CancelAsync();
        DateTime until = DateTime.UtcNow + PollFor;
        while (DateTime.UtcNow < until)
        {
            var events = (await handle.FetchHistoryAsync()).Events.Select(e => e.EventType).ToList();
            int requested = events.IndexOf(EventType.WorkflowExecutionCancelRequested);
            if (requested >= 0 && events.Skip(requested).Any(t => t is EventType.WorkflowTaskCompleted or EventType.WorkflowExecutionCanceled
                    or EventType.WorkflowExecutionCompleted or EventType.WorkflowExecutionFailed))
                return;
            await Task.Delay(20);
        }
        throw new TimeoutException("Waiting for the cancellation to be handled");
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await Task.WhenAll(_workers);
        _stop.Dispose();
        await Env.ShutdownAsync();
        Scenario.Dispose();
    }
}
