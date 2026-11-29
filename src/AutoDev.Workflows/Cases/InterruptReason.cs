namespace AutoDev.Workflows.Cases;

/// <summary>Why <c>CaseWorkflow</c> cancelled its running child or gate at a safe point (spec Sections 4.4 and 4.7).</summary>
public enum InterruptReason
{
    None,
    Pause,
    LeaseLost,
    Rerun,
    Cancel,
    TakeOver,
}
