using AutoDev.Contracts;
using AutoDev.Contracts.Gates;
using AutoDev.Workflows.Gates;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>
/// Test-only parent that forwards a clarification answer to a gate that has already closed, as <c>CaseWorkflow</c> can when
/// the gate closes between its last check and the signal (review finding WF-6). <paramref name="guarded"/> uses
/// <see cref="GateAnswers.TryForwardAsync"/>; otherwise it signals directly, which is what the case used to do.
/// </summary>
[Workflow]
public sealed class ClosedGateProbeWorkflow
{
    [WorkflowRun]
    public async Task<bool> RunAsync(GateSpec spec, InboxRef answer, bool guarded)
    {
        ChildWorkflowOptions options = new() { Id = spec.GateId, TaskQueue = TaskQueues.Orchestration, ParentClosePolicy = ParentClosePolicy.Abandon };
        ChildWorkflowHandle<HumanGateWorkflow, GateResult> gate = await Workflow.StartChildWorkflowAsync((HumanGateWorkflow wf) => wf.RunAsync(spec), options);
        await gate.GetResultAsync();
        if (guarded) return await GateAnswers.TryForwardAsync(gate, answer);
        await gate.SignalAsync(wf => wf.SubmitAnswerAsync(answer));
        return true;
    }
}
