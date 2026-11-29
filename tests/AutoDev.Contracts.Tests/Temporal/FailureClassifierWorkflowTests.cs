using AutoDev.Contracts.Model;
using AutoDev.Contracts.Temporal;
using Temporalio.Activities;
using Temporalio.Client;
using Temporalio.Common;
using Temporalio.Exceptions;
using Temporalio.Testing;
using Temporalio.Worker;
using Temporalio.Workflows;

namespace AutoDev.Contracts.Tests.Temporal;

/// <summary>
/// A non-retryable activity failure inside a phase child reaches the parent as a ChildWorkflowFailureException; the
/// classifier finds the root error type and park reason (spec Section 10.5), as the case workflow will.
/// </summary>
[Collection(TemporalCollection.Name)]
public sealed class FailureClassifierWorkflowTests(TemporalFixture temporal)
{
    [Fact]
    public async Task Child_failure_is_classified_by_its_root_error_type()
    {
        WorkflowEnvironment env = await temporal.GetEnvironmentAsync();
        string queue = "failures-" + Guid.NewGuid().ToString("N");
        using var worker = new TemporalWorker(env.Client, new TemporalWorkerOptions(queue)
            .AddWorkflow<ParentWorkflow>().AddWorkflow<ChildWorkflow>().AddAllActivities(new FailingActivities()));

        string result = await worker.ExecuteAsync(() => env.Client.ExecuteWorkflowAsync((ParentWorkflow wf) => wf.RunAsync(queue),
            new WorkflowOptions($"case/AD-2026-000043", queue)), TestContext.Current.CancellationToken);

        Assert.Equal($"{ErrorTypes.SpendLimit}|{ParkReason.SpendLimit}", result);
    }

    [Workflow]
    public sealed class ParentWorkflow
    {
        [WorkflowRun]
        public async Task<string> RunAsync(string queue)
        {
            try
            {
                var options = new ChildWorkflowOptions { Id = "case/AD-2026-000043/plan/v1", TaskQueue = queue, ParentClosePolicy = ParentClosePolicy.RequestCancel };
                await Workflow.ExecuteChildWorkflowAsync((ChildWorkflow wf) => wf.RunAsync(queue), options);
                return "no failure";
            }
            catch (ChildWorkflowFailureException e)
            {
                return $"{FailureClassifier.RootErrorType(e)}|{FailureClassifier.ParkReasonFor(e)}";
            }
        }
    }

    [Workflow]
    public sealed class ChildWorkflow
    {
        [WorkflowRun]
        public Task RunAsync(string queue) => Workflow.ExecuteActivityAsync((FailingActivities a) => a.CallModelAsync(),
            new ActivityOptions { TaskQueue = queue, StartToCloseTimeout = TimeSpan.FromSeconds(10), RetryPolicy = new RetryPolicy { MaximumAttempts = 3 } });
    }

    public sealed class FailingActivities
    {
        [Activity]
        public Task CallModelAsync() => throw new ApplicationFailureException("Spend limit reached", errorType: ErrorTypes.SpendLimit, nonRetryable: true);
    }
}
