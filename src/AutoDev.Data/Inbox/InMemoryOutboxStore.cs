namespace AutoDev.Data.Inbox;

/// <summary>In-memory <see cref="IOutboxStore"/>.</summary>
public sealed class InMemoryOutboxStore : IOutboxStore
{
    private readonly Lock _gate = new();
    private readonly List<(OutboxMessage Message, bool Published)> _messages = [];

    /// <inheritdoc />
    public Task EnqueueAsync(string topic, string key, string payloadJson, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate) _messages.Add((new OutboxMessage(_messages.Count + 1, topic, key, payloadJson, now), false));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxMessage>> ReadUnpublishedAsync(int max, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<OutboxMessage>>(_messages.Where(m => !m.Published).Take(max).Select(m => m.Message).ToList());
    }

    /// <inheritdoc />
    public Task MarkPublishedAsync(IReadOnlyList<long> ids, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            for (int i = 0; i < _messages.Count; i++)
            {
                if (ids.Contains(_messages[i].Message.Id)) _messages[i] = (_messages[i].Message, true);
            }
        }
        return Task.CompletedTask;
    }
}
