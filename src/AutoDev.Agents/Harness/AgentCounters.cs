namespace AutoDev.Agents.Harness;

/// <summary>
/// Run counters persisted in every checkpoint (spec Sections 5.3 and 5.4), so a retried attempt restores them,
/// including elapsed wall clock. <see cref="InputTokens"/> is the span-style cumulative total (cache reads included).
/// </summary>
public sealed class AgentCounters
{
    public int Turns { get; set; }

    public int ToolCalls { get; set; }

    public int PolicyDenials { get; set; }

    public long InputTokens { get; set; }

    public decimal CostUsd { get; set; }

    public long ElapsedMs { get; set; }

    public long LastTurnInputTokens { get; set; }

    public long LastTurnOutputTokens { get; set; }

    public decimal LastTurnCostUsd { get; set; }

    public long LastTurnMs { get; set; }

    /// <summary>Consecutive turns that ended at max_tokens.</summary>
    public int FailedTurns { get; set; }

    /// <summary>Elapsed wall clock.</summary>
    public TimeSpan Elapsed => TimeSpan.FromMilliseconds(ElapsedMs);
}
