using AutoDev.Contracts.Model;

namespace AutoDev.Data.Budget;

/// <summary>Admission rules shared by both budget stores (spec Sections 10.3 and 10.10).</summary>
public static class BudgetRules
{
    /// <summary>At 100% of the daily budget lanes P2 and P3 are denied; P0 and P1 continue up to 110%.</summary>
    public static decimal DailyCeilingFraction(LlmLane lane) => lane is LlmLane.P0 or LlmLane.P1 ? 1.10m : 1.00m;

    /// <summary>True when the tenant day admits <paramref name="reserveUsd"/> more on <paramref name="lane"/>.</summary>
    public static bool TenantAdmits(TenantDailySpend day, LlmLane lane, decimal reserveUsd) =>
        day.CommittedUsd + day.ReservedUsd + reserveUsd <= day.DailyBudgetUsd * DailyCeilingFraction(lane);

    /// <summary>The UTC day of <paramref name="now"/>.</summary>
    // TODO(spec §10.10): budgets reset at tenant midnight; until tenant time zones are configured the day is the UTC day.
    public static DateOnly Day(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime);
}
