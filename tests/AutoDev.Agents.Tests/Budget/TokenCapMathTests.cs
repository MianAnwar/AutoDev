using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Agents.Harness;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;

namespace AutoDev.Agents.Tests.Budget;

/// <summary>Token caps, projections and cost arithmetic (spec Sections 5.3, 5.5 and 10.10).</summary>
public sealed class TokenCapMathTests
{
    private static readonly AgentBudget Investigator = AgentCatalog.Get(AgentKind.Investigator).Budget;

    [Fact]
    public void EveryStepCeilingCoversItsWorstCaseReservation()
    {
        foreach (LlmStepDefinition step in LlmStepCatalog.All)
        {
            long maxInput = step.MaxInputTokens();
            Assert.True(maxInput > 0, step.Id);
            Assert.True(Pricing.ReservationUsd(maxInput, step.MaxTokens) <= step.UsdCeiling, step.Id);
        }
    }

    [Fact]
    public void CiTriageInputCapIsTwentyTwoAndAHalfThousandTokens() =>
        Assert.Equal(22_500, LlmStepCatalog.Get(LlmStepIds.CiTriage).MaxInputTokens());

    [Fact]
    public void CacheReadsCountTowardTheInputCap()
    {
        var cost = new AutoDev.Data.Budget.UsageCost(1_000, 500, 100, 40_000, 2_000, 0m);
        Assert.Equal(41_600, UsageMath.SpanInputTokens(cost));
    }

    [Fact]
    public void CostPricesCacheWritesByTtl() =>
        Assert.Equal(0.004m + 0.0025m + 0.0008m + 0.008m + 0.04m, Pricing.OpusUsd(1_000, 500, 100, 40_000, 2_000));

    [Fact]
    public void TheFirstCapThatTheNextTurnWouldExceedStopsTheRun()
    {
        var counters = new AgentCounters { ToolCalls = 10, InputTokens = 1_990_000, CostUsd = 1m };
        Assert.Equal(AgentBudgetStop.InputTokens, BudgetGuard.Check(counters, Investigator, new TurnEstimate(20_000, 0.1m, TimeSpan.Zero)));
        Assert.Null(BudgetGuard.Check(counters, Investigator, new TurnEstimate(5_000, 0.1m, TimeSpan.Zero)));
    }

    [Theory]
    [InlineData(40, 0, 0, 0, AgentBudgetStop.ToolCalls)]
    [InlineData(0, 0, 25, 0, AgentBudgetStop.WallClock)]
    [InlineData(0, 0, 0, 5.95, AgentBudgetStop.Usd)]
    public void EachCapStops(int toolCalls, long tokens, int minutes, double usd, AgentBudgetStop expected)
    {
        var counters = new AgentCounters { ToolCalls = toolCalls, InputTokens = tokens, ElapsedMs = minutes * 60_000L, CostUsd = (decimal)usd };
        Assert.Equal(expected, BudgetGuard.Check(counters, Investigator, new TurnEstimate(1_000, 0.10m, TimeSpan.FromSeconds(30))));
    }

    [Fact]
    public void AboveSixHundredThousandContextTokensIsAContextStop() =>
        Assert.Equal(AgentBudgetStop.Context, BudgetGuard.Check(new AgentCounters(), Investigator, new TurnEstimate(600_001, 0m, TimeSpan.Zero)));

    [Fact]
    public void TheNudgeComesAtEightyPercent()
    {
        Assert.False(BudgetGuard.NearLimit(new AgentCounters { ToolCalls = 31 }, Investigator));
        Assert.True(BudgetGuard.NearLimit(new AgentCounters { ToolCalls = 32 }, Investigator));
        Assert.True(BudgetGuard.NearLimit(new AgentCounters { CostUsd = 4.8m }, Investigator));
    }

    [Fact]
    public void TheNextTurnEstimateGrowsWithContext()
    {
        var counters = new AgentCounters { Turns = 3, LastTurnInputTokens = 50_000, LastTurnOutputTokens = 2_000, LastTurnCostUsd = 0.10m, LastTurnMs = 20_000 };
        TurnEstimate next = BudgetGuard.Estimate(counters, 0, pendingChars: 30_000);
        Assert.Equal(50_000 + 2_000 + TokenEstimator.FromCharacters(30_000), next.InputTokens);
        Assert.True(next.Usd > 0.10m);
        Assert.Equal(TimeSpan.FromSeconds(20), next.Duration);
    }

    [Fact]
    public void TheEstimatorOvercountsRatherThanUndercounts() => Assert.True(TokenEstimator.FromCharacters(4_000) >= 1_000);
}
