namespace AutoDev.LlmGateway.Lanes;

/// <summary>Token buckets in process memory (Local mode and tests).</summary>
public sealed class InMemoryTokenBucketStore : ITokenBucketStore
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, TokenBucketState> _buckets = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public Task<TokenBucketResult> TryTakeAsync(string key, long cost, long capacityPerMinute, long floor, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            TokenBucketResult result = TokenBucket.Take(_buckets.GetValueOrDefault(key), cost, capacityPerMinute, now, floor);
            _buckets[key] = result.State;
            return Task.FromResult(result);
        }
    }
}
