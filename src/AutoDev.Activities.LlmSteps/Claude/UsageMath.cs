using Anthropic.Models.Messages;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Data.Budget;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>
/// Token and cost arithmetic from a response's <c>Usage</c> (spec Sections 5.1, 5.3 and 7.2). <c>InputTokens</c>
/// excludes cache reads and writes; cost prices cache writes per TTL. Agent input caps use the span-style total,
/// which includes cache reads and writes.
/// </summary>
public static class UsageMath
{
    /// <summary>The actual cost of one response.</summary>
    public static UsageCost Cost(Usage usage, string model, string? requestId)
    {
        long write5m = usage.CacheCreation?.Ephemeral5mInputTokens ?? 0;
        long write1h = usage.CacheCreation?.Ephemeral1hInputTokens ?? 0;
        long cacheRead = usage.CacheReadInputTokens ?? 0;
        // Without a TTL breakdown, every cache write is priced at the 5-minute rate.
        if (usage.CacheCreation is null) write5m = usage.CacheCreationInputTokens ?? 0;
        decimal usd = Pricing.OpusUsd(usage.InputTokens, write5m, write1h, cacheRead, usage.OutputTokens);
        return new UsageCost(usage.InputTokens, write5m, write1h, cacheRead, usage.OutputTokens, usd, model, requestId);
    }

    /// <summary>The span value <c>gen_ai.usage.input_tokens</c>: uncached input plus cache writes plus cache reads.</summary>
    public static long SpanInputTokens(UsageCost cost) => cost.InputTokens + cost.CacheWrite5mTokens + cost.CacheWrite1hTokens + cost.CacheReadTokens;

    /// <summary>The manifest <c>usage</c> block.</summary>
    public static ManifestUsage Manifest(UsageCost cost) =>
        new(cost.InputTokens, cost.CacheWrite5mTokens + cost.CacheWrite1hTokens, cost.CacheWrite1hTokens, cost.CacheReadTokens, cost.OutputTokens, cost.Usd);

    /// <summary>The fraction of input served from cache.</summary>
    public static double CacheReadRatio(UsageCost cost)
    {
        long total = SpanInputTokens(cost);
        return total == 0 ? 0 : (double)cost.CacheReadTokens / total;
    }
}
