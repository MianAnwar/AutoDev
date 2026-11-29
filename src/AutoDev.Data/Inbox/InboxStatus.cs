namespace AutoDev.Data.Inbox;

/// <summary>Relay state of an inbox row.</summary>
public enum InboxStatus
{
    Pending,
    Dispatched,
    /// <summary>Failed to dispatch 10 times: parked and alerted (Section 10.5).</summary>
    Parked,
}
