namespace AutoDev.Contracts.Model;

/// <summary>Gate facts used by the spine (spec Sections 4.6 and 11.3).</summary>
public static class GateKindExtensions
{
    /// <summary>Gates during which <c>CaseWorkflow</c> re-checks base drift every 24 h: plan, scope, budget and escalation.</summary>
    public static bool WatchesBaseDrift(this GateKind kind) => kind is GateKind.PlanApproval or GateKind.ScopeChange
        or GateKind.BudgetExtension or GateKind.Escalation;

    /// <summary>Gates whose decision is an approval bound to a plan digest and quorum.</summary>
    public static bool IsApproval(this GateKind kind) => kind is GateKind.PlanApproval or GateKind.ScopeChange
        or GateKind.BudgetExtension;

    /// <summary>The case state that waits on this gate.</summary>
    public static CaseStateName WaitingState(this GateKind kind) => kind switch
    {
        GateKind.Clarification => CaseStateName.AwaitingClarification,
        GateKind.DuplicateConfirmation => CaseStateName.AwaitingDuplicateConfirmation,
        GateKind.PlanApproval => CaseStateName.AwaitingApproval,
        GateKind.ScopeChange => CaseStateName.AwaitingScopeApproval,
        GateKind.BudgetExtension => CaseStateName.AwaitingBudgetApproval,
        GateKind.Escalation => CaseStateName.Escalated,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
