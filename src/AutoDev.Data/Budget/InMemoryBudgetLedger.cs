using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using Microsoft.Extensions.Options;

namespace AutoDev.Data.Budget;

/// <summary>In-memory <see cref="IBudgetLedger"/> with the same admission rules.</summary>
public sealed class InMemoryBudgetLedger(IOptions<DataOptions> options) : IBudgetLedger
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string Tenant, string CaseId), CaseBudget> _cases = [];
    private readonly Dictionary<(string Tenant, DateOnly Day), (decimal Committed, decimal Reserved)> _days = [];
    private readonly Dictionary<string, (BudgetHold Hold, string Status)> _holds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _adjustments = new(StringComparer.Ordinal);
    private readonly List<(BudgetHold Hold, UsageCost Cost)> _costs = [];

    /// <inheritdoc />
    public Task<BudgetHold> ReserveAsync(BudgetReservation reservation, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_holds.TryGetValue(reservation.IdempotencyKey, out var existing)) return Task.FromResult(existing.Hold);
            CaseBudget budget = CaseBudgetLocked(reservation.Tenant, reservation.CaseId, reservation.Now);
            if (budget.SpentUsd + budget.ReservedUsd + reservation.ReserveUsd > budget.CapUsd) throw new BudgetExceededException(reservation.CaseId);
            DateOnly day = BudgetRules.Day(reservation.Now);
            TenantDailySpend spend = DayLocked(reservation.Tenant, day);
            if (!BudgetRules.TenantAdmits(spend, reservation.Lane, reservation.ReserveUsd)) throw new BudgetPausedException(reservation.Tenant);

            var hold = new BudgetHold($"hold_{Guid.NewGuid():N}", reservation.Tenant, reservation.CaseId, reservation.Step, reservation.ReserveUsd, day, reservation.Now);
            _holds[reservation.IdempotencyKey] = (hold, "held");
            _cases[(budget.Tenant, budget.CaseId)] = budget with { ReservedUsd = budget.ReservedUsd + hold.ReservedUsd };
            _days[(hold.Tenant, day)] = (spend.CommittedUsd, spend.ReservedUsd + hold.ReservedUsd);
            return Task.FromResult(hold);
        }
    }

    /// <inheritdoc />
    public Task CommitAsync(BudgetHold hold, UsageCost cost, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate) Settle(hold, cost.Usd, cost);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ReleaseAsync(BudgetHold hold, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate) Settle(hold, 0m, null);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<int> CommitStaleHoldsAsync(DateTimeOffset olderThan, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var stale = _holds.Values.Where(h => h.Status == "held" && h.Hold.CreatedAt < olderThan).Select(h => h.Hold).ToList();
            foreach (BudgetHold hold in stale) Settle(hold, hold.ReservedUsd, new UsageCost(0, 0, 0, 0, 0, hold.ReservedUsd));
            return Task.FromResult(stale.Count);
        }
    }

    /// <inheritdoc />
    public Task<CaseBudget> GetCaseBudgetAsync(string tenant, string caseId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(CaseBudgetLocked(tenant, caseId, now));
    }

    /// <inheritdoc />
    public Task<CaseBudget> AdjustCaseBudgetAsync(CaseBudgetAdjustment adjustment, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            CaseBudget budget = CaseBudgetLocked(adjustment.Tenant, adjustment.CaseId, now);
            if (!_adjustments.Add($"{adjustment.Tenant}|{adjustment.CaseId}|{adjustment.EventKey}")) return Task.FromResult(budget);
            CaseBudget adjusted = adjustment.Reason == BudgetAdjustmentReason.TierAssigned
                ? budget with { Tier = adjustment.Tier, CapUsd = adjustment.NewCapUsd, TierCapUsd = adjustment.NewCapUsd }
                : budget with { CapUsd = adjustment.NewCapUsd };
            _cases[(adjusted.Tenant, adjusted.CaseId)] = adjusted;
            return Task.FromResult(adjusted);
        }
    }

    /// <inheritdoc />
    public Task<TenantDailySpend> GetTenantDayAsync(string tenant, DateOnly day, CancellationToken cancellationToken = default)
    {
        lock (_gate) return Task.FromResult(DayLocked(tenant, day));
    }

    private void Settle(BudgetHold hold, decimal usd, UsageCost? cost)
    {
        var key = _holds.FirstOrDefault(h => h.Value.Hold.HoldId == hold.HoldId).Key;
        if (key is null || _holds[key].Status != "held") return;
        _holds[key] = (hold, cost is null ? "released" : "committed");
        CaseBudget budget = _cases[(hold.Tenant, hold.CaseId)];
        _cases[(hold.Tenant, hold.CaseId)] = budget with { ReservedUsd = budget.ReservedUsd - hold.ReservedUsd, SpentUsd = budget.SpentUsd + usd };
        var day = _days[(hold.Tenant, hold.Day)];
        _days[(hold.Tenant, hold.Day)] = (day.Committed + usd, day.Reserved - hold.ReservedUsd);
        if (cost is not null) _costs.Add((hold, cost));
    }

    private CaseBudget CaseBudgetLocked(string tenant, string caseId, DateTimeOffset now)
    {
        if (_cases.TryGetValue((tenant, caseId), out CaseBudget? budget)) return budget;
        decimal cap = options.Value.DefaultCaseCapUsd;
        return _cases[(tenant, caseId)] = new CaseBudget(tenant, caseId, null, cap, cap, 0m, 0m);
    }

    private TenantDailySpend DayLocked(string tenant, DateOnly day)
    {
        var (committed, reserved) = _days.GetValueOrDefault((tenant, day));
        decimal budget = options.Value.TenantDailyBudgetsUsd.TryGetValue(tenant, out decimal configured) ? configured : options.Value.DefaultTenantDailyBudgetUsd;
        return new TenantDailySpend(tenant, day, budget, committed, reserved);
    }
}
