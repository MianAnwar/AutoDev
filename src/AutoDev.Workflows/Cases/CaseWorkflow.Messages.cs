using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Cases;

public sealed partial class CaseWorkflow
{
    /// <summary>The case is open, the message belongs to this thread, and its dispatcher envelope verifies.</summary>
    [WorkflowUpdateValidator(nameof(RegisterMessageAsync))]
    public void ValidateRegisterMessage(InboundMessage message) =>
        Reject(CaseRules.RegisterMessage(_s, message, Workflow.UtcNow), WorkflowMessages.Case.RegisterMessage);

    /// <summary>
    /// Every inbound message, including the first (update ID = inbox ID). It carries an inbox ref, never text: the phase
    /// that uses it runs <c>RedactAndScan</c> and <c>content-safety-screen</c> first. Returns at once.
    /// </summary>
    [WorkflowUpdate(WorkflowMessages.Case.RegisterMessage)]
    public Task<CaseAck> RegisterMessageAsync(InboundMessage message)
    {
        if (_s.KeysLoaded) _s = _s.WithVerifiedMessage(message);         // the validator checked the envelope
        else _unverified.Add(message);                                      // verified once the keys load (StartUpAsync)
        return Task.FromResult(new CaseAck(_s.CaseId, _s.Name));
    }

    /// <summary>A PR webhook hint in a dispatcher-signed envelope; <c>FetchPrState</c> decides what happened.</summary>
    [WorkflowSignal(WorkflowMessages.Case.PrEvent)]
    public Task PrEventAsync(PrEvent e)
    {
        if (Verified(e)) _s = _s.WithHint(e);
        return Task.CompletedTask;
    }

    /// <summary>A CI webhook hint in a dispatcher-signed envelope.</summary>
    [WorkflowSignal(WorkflowMessages.Case.CiEvent)]
    public Task CiEventAsync(CiEvent e)
    {
        if (Verified(e)) _s = _s.WithHint(e);
        return Task.CompletedTask;
    }

    /// <summary>A lease grant from the repo coordinator, signed by <c>SignLeaseGrant</c>.</summary>
    [WorkflowSignal(WorkflowMessages.Case.RepoLeaseGranted)]
    public Task RepoLeaseGrantedAsync(RepoLease lease)
    {
        if (Verified(lease)) _s = _s.WithLease(lease);
        return Task.CompletedTask;
    }

    /// <summary>The coordinator expired or revoked the lease: the running child stops at a safe point and the phase re-runs.</summary>
    [WorkflowSignal(WorkflowMessages.Case.LeaseLost)]
    public Task LeaseLostAsync(LeaseLost lost)
    {
        if (!Verified(lost) || lost.CaseWorkflowId != _s.WorkflowId) return Task.CompletedTask;
        _s = _s.WithLeaseLost(lost.LeaseId);
        if (_s.Interrupt == InterruptReason.LeaseLost)
        {
            StopLeaseRenewal();
            _phaseCancel.Cancel();
        }
        return Task.CompletedTask;
    }

    /// <summary>Kill switch K2/K3 or an operator pause, signed by the kill-switch tooling; unsigned pauses are dropped.</summary>
    [WorkflowSignal(WorkflowMessages.Case.Pause)]
    public Task PauseAsync(PauseCommand command)
    {
        if (!Verified(command)) return Task.CompletedTask;
        CaseStateName before = _s.Name;
        _s = _s.WithPause(command, Workflow.UtcNow);
        if (_s.Paused && before != CaseStateName.Paused) _phaseCancel.Cancel();   // the running child or gate stops at a safe point
        return Task.CompletedTask;
    }

    /// <summary>An unsigned wake-up hint; the case re-checks control state before acting on it.</summary>
    [WorkflowSignal(WorkflowMessages.Case.Nudge)]
    public Task NudgeAsync(Nudge nudge)
    {
        _s = _s.WithNudge(nudge);
        return Task.CompletedTask;
    }

    /// <summary>Operator token for <c>case.rerun</c>, operator role, a phase that can re-run.</summary>
    [WorkflowUpdateValidator(nameof(RerunPhaseAsync))]
    public void ValidateRerunPhase(RerunPhaseRequest request) =>
        Reject(CaseRules.RerunPhase(_s, request, Workflow.UtcNow), WorkflowMessages.Case.RerunPhase);

    /// <summary>Cancels any running child at a safe point; the loop supersedes downstream artifacts and re-enters the phase.</summary>
    [WorkflowUpdate(WorkflowMessages.Case.RerunPhase)]
    public Task RerunPhaseAsync(RerunPhaseRequest request)
    {
        _s = _s.WithRerunRequest(request);
        _phaseCancel.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>A <c>case.takeover</c> token from the requester, case owner or an eligible approver.</summary>
    [WorkflowUpdateValidator(nameof(TakeOverAsync))]
    public void ValidateTakeOver(CaseCommand command) =>
        Reject(CaseRules.CaseCommand(_s, command, ActorActions.CaseTakeOver, Workflow.UtcNow), WorkflowMessages.Case.TakeOver);

    /// <summary>Right to human escalation: HandedOff.</summary>
    [WorkflowUpdate(WorkflowMessages.Case.TakeOver)]
    public Task TakeOverAsync(CaseCommand command)
    {
        _s = _s.WithTerminalRequest(CaseStateName.HandedOff, VerifiedActorToken.Read(command.ActorToken).EntraOid);
        _phaseCancel.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>A <c>case.cancel</c> token from the requester, case owner or an eligible approver.</summary>
    [WorkflowUpdateValidator(nameof(CancelAsync))]
    public void ValidateCancel(CaseCommand command) =>
        Reject(CaseRules.CaseCommand(_s, command, ActorActions.CaseCancel, Workflow.UtcNow), WorkflowMessages.Case.Cancel);

    /// <summary>Cancelled: lease and sandbox released; a PR that exists is commented and labelled.</summary>
    [WorkflowUpdate(WorkflowMessages.Case.Cancel)]
    public Task CancelAsync(CaseCommand command)
    {
        _s = _s.WithTerminalRequest(CaseStateName.Cancelled, VerifiedActorToken.Read(command.ActorToken).EntraOid);
        _phaseCancel.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>Applies only a signed BudgetExtension decision: CO up to 2 times the tier cap, EM above.</summary>
    [WorkflowUpdateValidator(nameof(AdjustBudgetAsync))]
    public void ValidateAdjustBudget(AdjustBudgetRequest request) =>
        Reject(CaseRules.AdjustBudget(_s, request, Workflow.UtcNow, out _), WorkflowMessages.Case.AdjustBudget);

    /// <summary>Re-applies the recorded BudgetExtension gate's approved cap (never a cap from the request; finding SEC-4).</summary>
    [WorkflowUpdate(WorkflowMessages.Case.AdjustBudget)]
    public Task AdjustBudgetAsync(AdjustBudgetRequest request)
    {
        // The validator verified the tokens and the cap against the recorded decision; the handler uses only that decision.
        _s = _s.WithBudgetAdjusted(Workflow.UtcNow);
        return Task.CompletedTask;
    }

    /// <summary>The case is paused and <c>ResumeRules</c> holds: K2 and above need distinct APO and SEC assertions.</summary>
    [WorkflowUpdateValidator(nameof(ResumeAsync))]
    public void ValidateResume(ResumeRequest request) => Reject(CaseRules.Resume(_s, request, Workflow.UtcNow), WorkflowMessages.Case.Resume);

    /// <summary>Back to the prior state; the interrupted phase re-runs from its inputs (via AwaitingRepoLease when needed).</summary>
    [WorkflowUpdate(WorkflowMessages.Case.Resume)]
    public Task ResumeAsync(ResumeRequest request)
    {
        _s = _s.Resumed(request, Workflow.UtcNow);
        return Task.CompletedTask;
    }

    /// <summary>Verifies a signed message against the loaded keys; before they load, it is buffered and verified later.</summary>
    private bool Verified(ISignedMessage message)
    {
        if (!_s.KeysLoaded)
        {
            _unverified.Add(message);
            return false;
        }
        EnvelopeCheck check = SignalEnvelopes.Verify(message, _s.TrustedKeys, Workflow.UtcNow);
        if (check == EnvelopeCheck.Valid) return true;
        Workflow.Logger.SecurityEventDropped(message.EnvelopeKind(), check.ToString());
        return false;
    }

    private static void Reject(string? reason, string update)
    {
        if (reason is null) return;
        Workflow.Logger.UpdateRejected(update, reason);
        throw new ApplicationFailureException($"Rejected: {reason}", errorType: "ValidatorRejected", nonRetryable: true);
    }
}
