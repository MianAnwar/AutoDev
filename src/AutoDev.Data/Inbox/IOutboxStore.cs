namespace AutoDev.Data.Inbox;

/// <summary>The analytics outbox: facts written in the same transaction as the change, relayed downstream later.</summary>
public interface IOutboxStore
{
    /// <summary>Topic for case transitions.</summary>
    const string CaseTransitionsTopic = "case.transitions";

    /// <summary>Appends a message (metadata JSON only).</summary>
    Task EnqueueAsync(string topic, string key, string payloadJson, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>The oldest unpublished messages.</summary>
    Task<IReadOnlyList<OutboxMessage>> ReadUnpublishedAsync(int max, CancellationToken cancellationToken = default);

    /// <summary>Marks messages published.</summary>
    Task MarkPublishedAsync(IReadOnlyList<long> ids, DateTimeOffset now, CancellationToken cancellationToken = default);
}
