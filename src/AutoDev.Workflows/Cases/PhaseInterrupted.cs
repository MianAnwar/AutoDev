namespace AutoDev.Workflows.Cases;

/// <summary>The running child or gate was cancelled at a safe point; the interrupted phase re-runs from its inputs later.</summary>
public sealed record PhaseInterrupted(InterruptReason Reason);
