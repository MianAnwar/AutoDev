namespace AutoDev.Contracts.Model;

/// <summary>Classification of <see cref="CaseStateName"/> values (spec Sections 4.3, 4.4 and 10.2). Pure and deterministic.</summary>
public static class CaseStateNameExtensions
{
    /// <summary>True for the 11 terminal states of Section 4.3.</summary>
    public static bool IsTerminal(this CaseStateName state) => state >= CaseStateName.Completed;

    /// <summary>True for the Paused and Parked overlays.</summary>
    public static bool IsOverlay(this CaseStateName state) => state is CaseStateName.Paused or CaseStateName.Parked;

    /// <summary>True for the 16 active states (not an overlay, not terminal).</summary>
    public static bool IsActive(this CaseStateName state) => !state.IsTerminal() && !state.IsOverlay();

    /// <summary>
    /// States that may hold a repo lease or a sandbox: a granted AwaitingRepoLease, Implementing, Verifying, Publishing
    /// and Revising (Section 11.3). Every other state releases both.
    /// </summary>
    public static bool UsesLease(this CaseStateName state) => state is CaseStateName.AwaitingRepoLease
        or CaseStateName.Implementing or CaseStateName.Verifying or CaseStateName.Publishing or CaseStateName.Revising;

    /// <summary>States in which the renewal coroutine renews a held lease every 30 min (Section 10.2).</summary>
    public static bool RenewsLease(this CaseStateName state) => state is CaseStateName.Implementing
        or CaseStateName.Verifying or CaseStateName.Publishing or CaseStateName.Revising;

    /// <summary>
    /// Waiting states and overlays whose entry releases the lease and destroys the sandbox (Section 4.3): AwaitingScopeApproval,
    /// AwaitingBudgetApproval, Escalated, Paused and Parked.
    /// </summary>
    public static bool ReleasesOnEntry(this CaseStateName state) => state is CaseStateName.AwaitingScopeApproval
        or CaseStateName.AwaitingBudgetApproval or CaseStateName.Escalated or CaseStateName.Paused or CaseStateName.Parked;

    /// <summary>States that wait on a human gate (each maps to a <see cref="GateKind"/>).</summary>
    public static bool IsHumanWait(this CaseStateName state) => state.GateKind() is not null;

    /// <summary>
    /// Machine states: the platform owns progress, so they count toward machine time and stall detection (Section 7.6).
    /// </summary>
    public static bool IsMachineState(this CaseStateName state) => state is CaseStateName.Received or CaseStateName.Triaging
        or CaseStateName.Investigating or CaseStateName.Planning or CaseStateName.Implementing or CaseStateName.Verifying
        or CaseStateName.Publishing or CaseStateName.Revising;

    /// <summary>The gate a waiting state runs, or null when the state runs no gate.</summary>
    public static GateKind? GateKind(this CaseStateName state) => state switch
    {
        CaseStateName.AwaitingClarification => Model.GateKind.Clarification,
        CaseStateName.AwaitingDuplicateConfirmation => Model.GateKind.DuplicateConfirmation,
        CaseStateName.AwaitingApproval => Model.GateKind.PlanApproval,
        CaseStateName.AwaitingScopeApproval => Model.GateKind.ScopeChange,
        CaseStateName.AwaitingBudgetApproval => Model.GateKind.BudgetExtension,
        CaseStateName.Escalated => Model.GateKind.Escalation,
        _ => null,
    };
}
