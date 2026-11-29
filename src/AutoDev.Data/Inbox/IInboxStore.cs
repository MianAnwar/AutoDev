namespace AutoDev.Data.Inbox;

/// <summary>
/// The durable inbox (spec Sections 3.1 and D13): ingress inserts after verifying the request and writing the raw body
/// to <c>restricted</c>; the dispatcher's InboxRelay claims pending rows and relays them to Temporal as inbox refs.
/// </summary>
public interface IInboxStore
{
    /// <summary>Dispatch attempts before a row is parked.</summary>
    const int MaxDispatchAttempts = 10;

    /// <summary>Inserts a row; false when the key already exists (a duplicate delivery: acknowledge with 200 and do nothing).</summary>
    Task<bool> TryInsertAsync(InboxRow row, CancellationToken cancellationToken = default);

    /// <summary>
    /// Claims up to <paramref name="max"/> pending rows that are not leased by another relay and not backing off, leasing
    /// them until <paramref name="now"/> + <paramref name="leaseFor"/>.
    /// </summary>
    Task<IReadOnlyList<InboxEntry>> ClaimPendingAsync(int max, TimeSpan leaseFor, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>Marks a row dispatched to <paramref name="caseId"/> and clears its actor token.</summary>
    Task MarkDispatchedAsync(string key, string caseId, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>Records a failed dispatch (error code only) and returns the new status; the 10th failure parks the row.</summary>
    Task<InboxStatus> RecordFailureAsync(string key, string errorCode, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    /// As <see cref="RecordFailureAsync(string, string, DateTimeOffset, CancellationToken)"/>, and no relay claims the row
    /// again before <paramref name="notBefore"/>: the back-off is shared by every dispatcher replica.
    /// </summary>
    Task<InboxStatus> RecordFailureAsync(string key, string errorCode, DateTimeOffset now, DateTimeOffset notBefore, CancellationToken cancellationToken = default);

    /// <summary>Clears actor tokens whose expiry is at or before <paramref name="now"/>; returns the count.</summary>
    Task<int> PurgeExpiredActorTokensAsync(DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>The row with <paramref name="key"/>, if any.</summary>
    Task<InboxEntry?> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Deletes rows past their dedupe window; returns the count.</summary>
    Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default);
}
