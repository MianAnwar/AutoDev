using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Catalog;

/// <summary>Per-call budget and routing of one LLM step (spec Sections 5.2, 5.5 and 10.3).</summary>
/// <param name="MaxTokens">max_tokens (4K to 32K, in thousands as the spec writes them).</param>
/// <param name="Timeout">Wall-clock budget of the call.</param>
/// <param name="UsdCeiling">The dollar ceiling reserved before the call; at least the worst-case reservation.</param>
/// <param name="OutputTypes">Artifact types the step writes, primary first.</param>
public sealed record LlmStepDefinition(string Id, Effort Effort, int MaxTokens, TimeSpan Timeout, decimal UsdCeiling, LlmLane Lane, IReadOnlyList<string> OutputTypes)
{
    /// <summary>Steps above 16K max_tokens stream through the accumulator (Section 5.2).</summary>
    public bool Streams() => MaxTokens > 16_000;

    /// <summary>The largest input estimate whose reservation still fits the ceiling: (ceiling x 1M - max_tokens x $20) / $4.</summary>
    public long MaxInputTokens() => (long)Math.Floor((UsdCeiling * 1_000_000m - MaxTokens * Pricing.OutputPerMTok) / Pricing.InputPerMTok);
}
