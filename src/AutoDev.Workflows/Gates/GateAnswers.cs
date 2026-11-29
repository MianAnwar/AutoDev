using AutoDev.Contracts;
using AutoDev.Contracts.Gates;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Gates;

/// <summary>Forwards clarification answers from <c>CaseWorkflow</c> to its open gate (spec Section 4.6). Workflow code only.</summary>
public static class GateAnswers
{
    /// <summary>
    /// Signals <c>SubmitAnswer</c>; false when the gate closed meanwhile and the signal failed (review finding WF-6). The
    /// failure is a Temporal exception that would otherwise fail the whole case, so the caller instead keeps the message
    /// and awaits the gate's result.
    /// </summary>
    public static async Task<bool> TryForwardAsync(ChildWorkflowHandle<HumanGateWorkflow, GateResult> gate, InboxRef answer)
    {
        try
        {
            await gate.SignalAsync(wf => wf.SubmitAnswerAsync(answer));
            return true;
        }
        catch (Exception e) when (e is TemporalException && !TemporalException.IsCanceledException(e))
        {
            Workflow.Logger.UpdateRejected(WorkflowMessages.Gate.SubmitAnswer, "gate_closed");
            return false;
        }
    }
}
