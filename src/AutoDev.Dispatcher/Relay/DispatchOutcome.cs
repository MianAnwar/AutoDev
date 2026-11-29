namespace AutoDev.Dispatcher.Relay;

/// <summary>What happened to one inbox row.</summary>
public enum DispatchStatus
{
    /// <summary>Delivered to Temporal; the row is marked dispatched.</summary>
    Dispatched,
    /// <summary>Nothing to deliver (ineligible sender, closed case, rejected Update, not an AutoDev PR); marked dispatched with the code.</summary>
    Dropped,
    /// <summary>Held (K1 intake pause): the row stays pending and is retried after its lease expires.</summary>
    Deferred,
}

/// <summary>The result of <see cref="InboxDispatcher.DispatchAsync"/>; <see cref="Code"/> is a stable reason code.</summary>
public sealed record DispatchOutcome(DispatchStatus Status, string Code, string? CaseId = null)
{
    public static DispatchOutcome Dispatched(string caseId) => new(DispatchStatus.Dispatched, "ok", caseId);
    public static DispatchOutcome Dropped(string code, string? caseId = null) => new(DispatchStatus.Dropped, code, caseId);
    public static DispatchOutcome Deferred(string code) => new(DispatchStatus.Deferred, code);
}
