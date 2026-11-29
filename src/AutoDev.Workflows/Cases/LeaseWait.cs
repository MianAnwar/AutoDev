namespace AutoDev.Workflows.Cases;

/// <summary>How a wait in AwaitingRepoLease ended.</summary>
public enum LeaseWait
{
    Granted,
    /// <summary>A timer fired (escalation after 24 h in the queue).</summary>
    TimerDue,
}
