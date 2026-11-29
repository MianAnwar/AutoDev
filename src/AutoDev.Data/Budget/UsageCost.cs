namespace AutoDev.Data.Budget;

/// <summary>The actual cost of a call from its <c>Usage</c> (input excludes cache reads and writes).</summary>
public sealed record UsageCost(long InputTokens, long CacheWrite5mTokens, long CacheWrite1hTokens, long CacheReadTokens, long OutputTokens, decimal Usd,
    string? Model = null, string? RequestId = null);
