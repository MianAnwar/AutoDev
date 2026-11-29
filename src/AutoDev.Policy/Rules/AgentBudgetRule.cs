namespace AutoDev.Policy.Rules;

/// <summary>Per-run caps of one agent (spec Section 5.5).</summary>
public sealed class AgentBudgetRule
{
    public int ToolCalls { get; set; }

    public long InputTokens { get; set; }

    public double WallClockMinutes { get; set; }

    public decimal Usd { get; set; }
}
