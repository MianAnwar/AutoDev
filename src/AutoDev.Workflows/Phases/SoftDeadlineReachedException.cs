namespace AutoDev.Workflows.Phases;

/// <summary>
/// Thrown inside a phase when its soft deadline has passed before the next activity (spec Section 4.2); the phase
/// catches it and returns its <c>Incomplete</c> variant. It never leaves the phase workflow.
/// </summary>
public sealed class SoftDeadlineReachedException() : Exception("The phase soft deadline has passed");
