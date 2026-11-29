namespace AutoDev.Contracts.Catalog;

/// <summary>
/// <c>claude-opus-5-5</c> prices per million tokens (spec Sections 5.1, 11.4 and 12.1): input $4.00; cache write $5.00
/// (5-minute TTL) or $8.00 (1-hour TTL); cache read $0.20; output $20.00. Cost is computed from <c>Usage</c>, where input
/// excludes cache reads and writes, never from spans.
/// </summary>
public static class Pricing
{
    public const decimal InputPerMTok = 4.00m;
    public const decimal CacheWrite5mPerMTok = 5.00m;
    public const decimal CacheWrite1hPerMTok = 8.00m;
    public const decimal CacheReadPerMTok = 0.20m;
    public const decimal OutputPerMTok = 20.00m;

    /// <summary>The cost of one response's usage.</summary>
    public static decimal OpusUsd(long input, long write5m, long write1h, long cacheRead, long output) =>
        (input * InputPerMTok + write5m * CacheWrite5mPerMTok + write1h * CacheWrite1hPerMTok + cacheRead * CacheReadPerMTok + output * OutputPerMTok) / 1_000_000m;

    /// <summary>The worst case reserved before a call: maximum input estimate at the input price plus max_tokens at the output price.</summary>
    public static decimal ReservationUsd(long maxInputTokens, long maxTokens) =>
        (maxInputTokens * InputPerMTok + maxTokens * OutputPerMTok) / 1_000_000m;
}
