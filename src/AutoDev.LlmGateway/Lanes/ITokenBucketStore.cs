namespace AutoDev.LlmGateway.Lanes;

/// <summary>Atomic token buckets keyed by (workspace, model). Redis in Production, in-memory in Local mode.</summary>
public interface ITokenBucketStore
{
    /// <summary>Tries to take <paramref name="cost"/> tokens from <paramref name="key"/>, leaving at least <paramref name="floor"/>.</summary>
    Task<TokenBucketResult> TryTakeAsync(string key, long cost, long capacityPerMinute, long floor, DateTimeOffset now, CancellationToken ct);
}
