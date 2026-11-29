namespace AutoDev.Data.Cases;

/// <summary>
/// One case per thread (spec Sections 3.3 and 10.2). Case IDs are <c>AD-{yyyy}-{seq:D6}</c>, allocated from a per-year
/// sequence. A reopen allocates a new case for the same thread and keeps the old mapping as history.
/// </summary>
public interface ICaseThreadStore
{
    /// <summary>The thread's current case, allocating a new case ID when the thread has none.</summary>
    Task<CaseThreadResult> GetOrCreateAsync(string threadKey, string tenant, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>The thread's current case, if any.</summary>
    Task<CaseThread?> FindByThreadAsync(string threadKey, CancellationToken cancellationToken = default);

    /// <summary>The mapping of <paramref name="caseId"/> (current or superseded).</summary>
    Task<CaseThread?> FindByCaseAsync(string caseId, CancellationToken cancellationToken = default);

    /// <summary>Allocates a new case for the thread with <c>reopenOf</c> = its current case. Not idempotent.</summary>
    Task<CaseThread> ReopenAsync(string threadKey, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// As <see cref="ReopenAsync(string, DateTimeOffset, CancellationToken)"/>, idempotent by <paramref name="inboxKey"/>: the
    /// inbox row that asked for the reopen. A redelivered row returns the case its first delivery allocated.
    /// </summary>
    Task<CaseThread> ReopenAsync(string threadKey, string inboxKey, DateTimeOffset now, CancellationToken cancellationToken = default);
}
