using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;

namespace AutoDev.Agents.Harness;

/// <summary>
/// Hard per-run caps checked before every turn against projected values (spec Sections 5.3, 5.4 and 5.5): projected =
/// counter so far plus the next turn's estimate. The first cap that would be exceeded ends the run as a budget stop.
/// Above 600K context tokens the run ends with a context stop.
/// </summary>
public static class BudgetGuard
{
    /// <summary>Output tokens assumed for the first turn's cost estimate.</summary>
    public const int FirstTurnOutputEstimate = 4_096;

    /// <summary>The cap the next turn would exceed, or null.</summary>
    public static AgentBudgetStop? Check(AgentCounters counters, AgentBudget budget, TurnEstimate next)
    {
        if (next.InputTokens > AgentCatalog.ContextLimitTokens) return AgentBudgetStop.Context;
        if (counters.ToolCalls + 1 > budget.ToolCalls) return AgentBudgetStop.ToolCalls;
        if (counters.InputTokens + next.InputTokens > budget.InputTokens) return AgentBudgetStop.InputTokens;
        if (counters.Elapsed + next.Duration > budget.WallClock) return AgentBudgetStop.WallClock;
        if (counters.CostUsd + next.Usd > budget.Usd) return AgentBudgetStop.Usd;
        return null;
    }

    /// <summary>True at 80% of any cap: time to append the "finish and submit" system message.</summary>
    public static bool NearLimit(AgentCounters counters, AgentBudget budget) =>
        counters.ToolCalls >= budget.ToolCalls * AgentCatalog.NudgeAtBudgetFraction ||
        counters.InputTokens >= budget.InputTokens * AgentCatalog.NudgeAtBudgetFraction ||
        counters.Elapsed.TotalMilliseconds >= budget.WallClock.TotalMilliseconds * AgentCatalog.NudgeAtBudgetFraction ||
        counters.CostUsd >= budget.Usd * (decimal)AgentCatalog.NudgeAtBudgetFraction;

    /// <summary>
    /// The next turn's estimate: the last request's context plus the last reply and the new tool results; cost scales
    /// the last turn's cost by context growth. The first turn is priced as a full cache write plus a short reply.
    /// </summary>
    public static TurnEstimate Estimate(AgentCounters counters, long firstPromptChars, long pendingChars)
    {
        if (counters.Turns == 0)
        {
            long first = TokenEstimator.FromCharacters(firstPromptChars);
            return new TurnEstimate(first, Pricing.OpusUsd(0, first, 0, 0, FirstTurnOutputEstimate), TimeSpan.Zero);
        }
        long input = counters.LastTurnInputTokens + counters.LastTurnOutputTokens + TokenEstimator.FromCharacters(pendingChars);
        decimal growth = counters.LastTurnInputTokens == 0 ? 1m : Math.Max(1m, (decimal)input / counters.LastTurnInputTokens);
        return new TurnEstimate(input, counters.LastTurnCostUsd * growth, TimeSpan.FromMilliseconds(counters.LastTurnMs));
    }

    /// <summary>The <c>budget</c> metric label of a stop (Section 7.4).</summary>
    public static string Label(AgentBudgetStop stop) => stop switch
    {
        AgentBudgetStop.ToolCalls => "calls",
        AgentBudgetStop.InputTokens => "tokens",
        AgentBudgetStop.WallClock => "wall",
        AgentBudgetStop.Usd => "usd",
        _ => "context",
    };
}
