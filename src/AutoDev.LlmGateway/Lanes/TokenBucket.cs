namespace AutoDev.LlmGateway.Lanes;

/// <summary>
/// Token-bucket arithmetic shared by the in-memory store and the Redis Lua script (spec Section 10.3): the bucket
/// refills continuously at capacity per minute and a request takes its estimated uncached input tokens.
/// </summary>
public static class TokenBucket
{
    /// <summary>
    /// The bucket after refilling to <paramref name="now"/> and trying to take <paramref name="cost"/>, leaving at least
    /// <paramref name="floor"/> tokens (P3 uses half the capacity, so it runs only below 50% utilization).
    /// </summary>
    public static TokenBucketResult Take(TokenBucketState? state, long cost, long capacityPerMinute, DateTimeOffset now, long floor = 0)
    {
        double perMs = capacityPerMinute / 60_000.0;
        double tokens = state is null ? capacityPerMinute : Math.Min(capacityPerMinute, state.Tokens + Math.Max(0, (now - state.UpdatedAt).TotalMilliseconds) * perMs);
        long needed = Math.Min(cost, capacityPerMinute) + floor;
        if (tokens >= needed)
        {
            double left = tokens - Math.Min(cost, capacityPerMinute);
            return new TokenBucketResult(true, TimeSpan.Zero, new TokenBucketState(left, now), left / capacityPerMinute);
        }
        TimeSpan wait = TimeSpan.FromMilliseconds(Math.Ceiling((needed - tokens) / perMs));
        return new TokenBucketResult(false, wait, new TokenBucketState(tokens, now), tokens / capacityPerMinute);
    }
}
