namespace AutoDev.Workflows.Cases;

/// <summary>An InReview timer fired without a webhook hint: nudge, CI re-run follow-up, stale notice or reconcile.</summary>
public sealed record ReviewTimerDue(DateTimeOffset At);
