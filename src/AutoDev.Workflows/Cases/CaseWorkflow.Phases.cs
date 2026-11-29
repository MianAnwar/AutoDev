using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Phases;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace AutoDev.Workflows.Cases;

public sealed partial class CaseWorkflow
{
    // One typed call per phase (a generic helper would name every child after an interface; Section 11.3 notes).
    // Phase children are Pinned on their own Worker Deployment; only Publish performs external writes.

    private Task<IntakeOutcome> IntakeAsync()
    {
        // The messages travel as inbox refs; Intake stores, redacts, screens and routes them (Section 2.3 rows 5 to 10).
        PhaseInput input = _s.PhaseInput(PhaseKind.Intake);
        return Workflow.ExecuteChildWorkflowAsync((IntakeWorkflow wf) => wf.RunAsync(input), PhaseOptions(input));
    }

    private Task<InvestigationOutcome> InvestigateAsync(PhaseInput input)
    {
        _s = _s.WithPhaseStarted(PhaseKind.Investigate);
        return Workflow.ExecuteChildWorkflowAsync((InvestigationWorkflow wf) => wf.RunAsync(input), PhaseOptions(input));
    }

    private Task<PlanningOutcome> PlanAsync(PhaseInput input) =>
        Workflow.ExecuteChildWorkflowAsync((PlanningWorkflow wf) => wf.RunAsync(input), PhaseOptions(input));

    private Task<ImplOutcome> ImplementAsync(PhaseInput input)
    {
        _s = _s.WithPhaseStarted(PhaseKind.Implement);
        return Workflow.ExecuteChildWorkflowAsync((ImplementationWorkflow wf) => wf.RunAsync(input), PhaseOptions(input));
    }

    private Task<VerifyOutcome> VerifyAsync(PhaseInput input)
    {
        _s = _s.WithPhaseStarted(PhaseKind.Verify);
        return Workflow.ExecuteChildWorkflowAsync((VerificationWorkflow wf) => wf.RunAsync(input), PhaseOptions(input));
    }

    private Task<PrPublication> PublishAsync(PhaseInput input) =>
        Workflow.ExecuteChildWorkflowAsync((PublishWorkflow wf) => wf.RunAsync(input), PhaseOptions(input));

    private ChildWorkflowOptions PhaseOptions(PhaseInput input) => new()
    {
        Id = input.WorkflowId(),                                            // a1, a2 ... or v1, v2; infrastructure re-runs a{k}.r{m}
        TaskQueue = TaskQueues.Phases,
        ParentClosePolicy = ParentClosePolicy.RequestCancel,                // the default is Terminate
        ExecutionTimeout = input.Budget.SoftDeadline + TimeSpan.FromMinutes(15),   // the phase returns Incomplete at its soft deadline
        CancellationToken = _phaseCancel.Token,                             // Pause, LeaseLost, RerunPhase, Cancel
        // No RetryPolicy: a failed child is a parent decision.
    };

    /// <summary>
    /// Revising runs Implementation, Verification and Publish to the same PR, one child per pass. The transition function
    /// tracks the step and routes to AwaitingRepoLease first when the round holds no lease (Section 10.2).
    /// </summary>
    private async Task<object> RunRevisionAsync()
    {
        if (_s.Data.RevisionStep == PhaseKind.Verify) return await VerifyAsync(_s.PhaseInput(PhaseKind.Verify));
        if (_s.Data.RevisionStep == PhaseKind.Publish) return await PublishAsync(_s.PhaseInput(PhaseKind.Publish));
        return await ImplementAsync(_s.PhaseInput(PhaseKind.Implement));
    }

    /// <summary>Right after G1, before every Implementation and Publish, and every 24 h while a gate is open (Section 4.6).</summary>
    private Task<DriftResult> CheckBaseDriftAsync()
    {
        if (_s.Data.Repo is not { } pin) return Task.FromResult(new DriftResult(false, "", []));
        DriftCheckRequest request = new(pin, _s.Data.ScopePaths);
        return Workflow.ExecuteActivityAsync((IRepoActivities a) => a.CheckBaseDriftAsync(request), Cancellable(ActivityOptionsCatalog.Integrations));
    }

    /// <summary>
    /// Before implementing (Section 4.6): kill-switch state and policy version through <c>GetControlState</c>, and approval
    /// validity (7 days Low and Medium, 3 days High).
    /// </summary>
    private async Task<ImplementBlocked?> PreImplementCheckAsync()
    {
        ControlState control = await GetControlStateAsync(cancellable: true);
        if (control.IsEngaged(PauseLevel.K2))
        {
            Contracts.Activities.KillSwitchState? engaged = control.Engaged.Where(k => k.Level >= PauseLevel.K2).OrderByDescending(k => k.Level).FirstOrDefault();
            return new ImplementBlocked(control.FlagsStale && engaged is null ? "flags_stale" : "kill_switch", engaged?.Level ?? PauseLevel.K2, engaged?.CommandId);
        }
        // TODO(spec §4.6): a changed policy version should re-evaluate the plan's risk; it is logged only for now.
        if (_s.Data.PolicyVersion is { } pinned && control.PolicyVersion != pinned)
            Workflow.Logger.CaseMoved(_s.CaseId, _s.Name.ToString(), _s.Name.ToString(), $"policy_version_changed:{control.PolicyVersion}");
        return _s.ApprovalValidAt(Workflow.UtcNow) ? null : new ImplementBlocked("approval_expired");
    }

    private async Task<CaseCardPosted> PostCaseCardAsync()
    {
        // A card posted before a Pause was kept (finding WF-1): after Resume the case moves on without a second card.
        if (_s.Data.CaseCard is { } existing) return new CaseCardPosted(existing);
        CaseCard card = _s.CaseCard();
        try
        {
            ChatMessageRef posted = await Workflow.ExecuteActivityAsync((IChatActivities a) => a.PostCaseCardAsync(card), Cancellable(ActivityOptionsCatalog.Chat));
            return new CaseCardPosted(posted);
        }
        catch (ActivityFailureException e) when (!TemporalException.IsCanceledException(e))
        {
            Workflow.UpsertTypedSearchAttributes(AutoDevSearchAttributes.NotificationDebt.ValueSet(true));   // best-effort: never parks
            Workflow.Logger.NotificationDebt("PostCaseCard", FailureClassifierType(e));
            return CaseCardPosted.Debt;
        }
    }
}
