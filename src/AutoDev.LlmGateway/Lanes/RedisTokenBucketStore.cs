using StackExchange.Redis;

namespace AutoDev.LlmGateway.Lanes;

/// <summary>
/// Token buckets shared by every gateway replica in Redis (spec Section 10.3): one Lua script applies the
/// <see cref="TokenBucket"/> arithmetic atomically. Redis holds only rate buckets, never budgets.
/// </summary>
public sealed class RedisTokenBucketStore(IConnectionMultiplexer redis) : ITokenBucketStore
{
    private const string Script = """
        local capacity = tonumber(ARGV[1])
        local cost = math.min(tonumber(ARGV[2]), capacity)
        local now = tonumber(ARGV[3])
        local needed = cost + tonumber(ARGV[4])
        local perMs = capacity / 60000
        local state = redis.call('HMGET', KEYS[1], 'tokens', 'ts')
        local tokens = capacity
        if state[1] then tokens = math.min(capacity, tonumber(state[1]) + math.max(0, now - tonumber(state[2])) * perMs) end
        local granted = 0
        local wait = 0
        if tokens >= needed then tokens = tokens - cost granted = 1 else wait = math.ceil((needed - tokens) / perMs) end
        redis.call('HSET', KEYS[1], 'tokens', tostring(tokens), 'ts', tostring(now))
        redis.call('PEXPIRE', KEYS[1], 120000)
        return { granted, wait, tostring(tokens) }
        """;

    /// <inheritdoc />
    public async Task<TokenBucketResult> TryTakeAsync(string key, long cost, long capacityPerMinute, long floor, DateTimeOffset now, CancellationToken ct)
    {
        var result = (RedisResult[])(await redis.GetDatabase().ScriptEvaluateAsync(Script, [new RedisKey("autodev:bucket:" + key)],
            [capacityPerMinute, cost, now.ToUnixTimeMilliseconds(), floor]))!;
        double tokens = double.Parse((string)result[2]!, System.Globalization.CultureInfo.InvariantCulture);
        return new TokenBucketResult((int)result[0] == 1, TimeSpan.FromMilliseconds((long)result[1]), new TokenBucketState(tokens, now), tokens / capacityPerMinute);
    }
}
