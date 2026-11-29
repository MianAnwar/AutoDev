using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using AutoDev.Data.Postgres;
using Microsoft.Extensions.Options;
using Npgsql;

namespace AutoDev.Data.Budget;

/// <summary>
/// PostgreSQL <see cref="IBudgetLedger"/>. Reservations lock the case row and the tenant-day row
/// (<c>SELECT ... FOR UPDATE</c>) so concurrent reservations cannot overshoot a cap.
/// </summary>
public sealed class NpgsqlBudgetLedger(NpgsqlDataSource dataSource, IOptions<DataOptions> options) : IBudgetLedger
{
    /// <inheritdoc />
    public async Task<BudgetHold> ReserveAsync(BudgetReservation reservation, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(cancellationToken);
        if (await FindHoldAsync(connection, tx, reservation.IdempotencyKey, cancellationToken) is { } existing) return existing;

        CaseBudget budget = await LockCaseAsync(connection, tx, reservation.Tenant, reservation.CaseId, reservation.Now, cancellationToken);
        if (budget.SpentUsd + budget.ReservedUsd + reservation.ReserveUsd > budget.CapUsd) throw new BudgetExceededException(reservation.CaseId);
        DateOnly day = BudgetRules.Day(reservation.Now);
        TenantDailySpend spend = await LockDayAsync(connection, tx, reservation.Tenant, day, cancellationToken);
        if (!BudgetRules.TenantAdmits(spend, reservation.Lane, reservation.ReserveUsd)) throw new BudgetPausedException(reservation.Tenant);

        var hold = new BudgetHold($"hold_{Guid.NewGuid():N}", reservation.Tenant, reservation.CaseId, reservation.Step, reservation.ReserveUsd, day, reservation.Now);
        await using (NpgsqlCommand insert = Db.Command(connection,
            """
            INSERT INTO budget_holds (hold_id, idempotency_key, tenant, case_id, step, lane, day, reserved_usd, status, team, lob, repo, created_at)
            VALUES (@hold, @key, @tenant, @case, @step, @lane, @day, @usd, 'held', @team, @lob, @repo, @now)
            """, tx)
            .With("hold", hold.HoldId).With("key", reservation.IdempotencyKey).With("tenant", hold.Tenant).With("case", hold.CaseId)
            .With("step", hold.Step).With("lane", reservation.Lane.ToString()).With("day", day).With("usd", hold.ReservedUsd)
            .With("team", reservation.Team).With("lob", reservation.Lob).With("repo", reservation.Repo).With("now", reservation.Now))
        {
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        await ShiftAsync(connection, tx, hold, reservedDelta: hold.ReservedUsd, committedDelta: 0m, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return hold;
    }

    /// <inheritdoc />
    public Task CommitAsync(BudgetHold hold, UsageCost cost, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        SettleAsync(hold, cost.Usd, cost, now, cancellationToken);

    /// <inheritdoc />
    public Task ReleaseAsync(BudgetHold hold, DateTimeOffset now, CancellationToken cancellationToken = default) =>
        SettleAsync(hold, 0m, null, now, cancellationToken);

    /// <inheritdoc />
    public async Task<int> CommitStaleHoldsAsync(DateTimeOffset olderThan, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var stale = new List<BudgetHold>();
        await using (NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken))
        await using (NpgsqlCommand command = Db.Command(connection,
            "SELECT hold_id, tenant, case_id, step, reserved_usd, day, created_at FROM budget_holds WHERE status = 'held' AND created_at < @before")
            .With("before", olderThan))
        await using (NpgsqlDataReader r = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await r.ReadAsync(cancellationToken))
                stale.Add(new BudgetHold(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetFieldValue<DateOnly>(5), r.Timestamp(6)));
        }
        foreach (BudgetHold hold in stale)
            await SettleAsync(hold, hold.ReservedUsd, new UsageCost(0, 0, 0, 0, 0, hold.ReservedUsd), now, cancellationToken, source: "reservation");
        return stale.Count;
    }

    /// <inheritdoc />
    public async Task<CaseBudget> GetCaseBudgetAsync(string tenant, string caseId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(cancellationToken);
        CaseBudget budget = await LockCaseAsync(connection, tx, tenant, caseId, now, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return budget;
    }

    /// <inheritdoc />
    public async Task<CaseBudget> AdjustCaseBudgetAsync(CaseBudgetAdjustment adjustment, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(cancellationToken);
        CaseBudget budget = await LockCaseAsync(connection, tx, adjustment.Tenant, adjustment.CaseId, now, cancellationToken);
        await using (NpgsqlCommand record = Db.Command(connection,
            """
            INSERT INTO budget_adjustments (event_key, tenant, case_id, new_cap_usd, reason, gate_id, approved_by_oid, created_at)
            VALUES (@key, @tenant, @case, @cap, @reason, @gate, @by, @now) ON CONFLICT (tenant, case_id, event_key) DO NOTHING
            """, tx)
            .With("key", adjustment.EventKey).With("tenant", adjustment.Tenant).With("case", adjustment.CaseId).With("cap", adjustment.NewCapUsd)
            .With("reason", adjustment.Reason.ToString()).With("gate", adjustment.GateId).With("by", adjustment.ApprovedByOid).With("now", now))
        {
            if (await record.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                await tx.CommitAsync(cancellationToken);
                return budget;
            }
        }
        CaseBudget adjusted = adjustment.Reason == BudgetAdjustmentReason.TierAssigned
            ? budget with { Tier = adjustment.Tier, CapUsd = adjustment.NewCapUsd, TierCapUsd = adjustment.NewCapUsd }
            : budget with { CapUsd = adjustment.NewCapUsd };
        await using (NpgsqlCommand update = Db.Command(connection,
            "UPDATE case_budgets SET tier = @tier, cap_usd = @cap, tier_cap_usd = @tierCap, updated_at = @now WHERE tenant = @tenant AND case_id = @case", tx)
            .With("tier", adjusted.Tier?.ToString()).With("cap", adjusted.CapUsd).With("tierCap", adjusted.TierCapUsd).With("now", now)
            .With("tenant", adjusted.Tenant).With("case", adjusted.CaseId))
        {
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
        await tx.CommitAsync(cancellationToken);
        return adjusted;
    }

    /// <inheritdoc />
    public async Task<TenantDailySpend> GetTenantDayAsync(string tenant, DateOnly day, CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(cancellationToken);
        TenantDailySpend spend = await LockDayAsync(connection, tx, tenant, day, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return spend;
    }

    private async Task SettleAsync(BudgetHold hold, decimal usd, UsageCost? cost, DateTimeOffset now, CancellationToken cancellationToken, string source = "usage")
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await connection.BeginTransactionAsync(cancellationToken);
        await using (NpgsqlCommand settle = Db.Command(connection,
            "UPDATE budget_holds SET status = @status, committed_usd = @usd, settled_at = @now WHERE hold_id = @hold AND status = 'held'", tx)
            .With("status", cost is null ? "released" : "committed").With("usd", usd).With("now", now).With("hold", hold.HoldId))
        {
            if (await settle.ExecuteNonQueryAsync(cancellationToken) == 0) return;      // already settled: idempotent
        }
        await LockCaseAsync(connection, tx, hold.Tenant, hold.CaseId, now, cancellationToken);
        await LockDayAsync(connection, tx, hold.Tenant, hold.Day, cancellationToken);
        await ShiftAsync(connection, tx, hold, reservedDelta: -hold.ReservedUsd, committedDelta: usd, cancellationToken);
        if (cost is not null)
        {
            await using NpgsqlCommand entry = Db.Command(connection,
                """
                INSERT INTO cost_entries (tenant, case_id, day, step, model, request_id, input_tokens, cache_write_5m_tokens, cache_write_1h_tokens,
                                          cache_read_tokens, output_tokens, usd, team, lob, repo, source, hold_id, created_at)
                SELECT tenant, case_id, day, step, @model, @request, @input, @w5, @w1, @read, @output, @usd, team, lob, repo, @source, hold_id, @now
                FROM budget_holds WHERE hold_id = @hold
                """, tx)
                .With("model", cost.Model).With("request", cost.RequestId).With("input", cost.InputTokens).With("w5", cost.CacheWrite5mTokens)
                .With("w1", cost.CacheWrite1hTokens).With("read", cost.CacheReadTokens).With("output", cost.OutputTokens).With("usd", cost.Usd)
                .With("source", source).With("now", now).With("hold", hold.HoldId);
            await entry.ExecuteNonQueryAsync(cancellationToken);
        }
        await tx.CommitAsync(cancellationToken);
    }

    private static async Task ShiftAsync(NpgsqlConnection connection, NpgsqlTransaction tx, BudgetHold hold, decimal reservedDelta, decimal committedDelta,
        CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = Db.Command(connection,
            """
            UPDATE case_budgets SET reserved_usd = reserved_usd + @reserved, spent_usd = spent_usd + @committed WHERE tenant = @tenant AND case_id = @case;
            UPDATE tenant_daily_spend SET reserved_usd = reserved_usd + @reserved, committed_usd = committed_usd + @committed WHERE tenant = @tenant AND day = @day;
            """, tx)
            .With("reserved", reservedDelta).With("committed", committedDelta).With("tenant", hold.Tenant).With("case", hold.CaseId).With("day", hold.Day);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<BudgetHold?> FindHoldAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string key, CancellationToken cancellationToken)
    {
        await using NpgsqlCommand command = Db.Command(connection,
            "SELECT hold_id, tenant, case_id, step, reserved_usd, day, created_at FROM budget_holds WHERE idempotency_key = @key", tx).With("key", key);
        await using NpgsqlDataReader r = await command.ExecuteReaderAsync(cancellationToken);
        return await r.ReadAsync(cancellationToken)
            ? new BudgetHold(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDecimal(4), r.GetFieldValue<DateOnly>(5), r.Timestamp(6))
            : null;
    }

    private async Task<CaseBudget> LockCaseAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string tenant, string caseId, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        decimal cap = options.Value.DefaultCaseCapUsd;
        await using (NpgsqlCommand ensure = Db.Command(connection,
            "INSERT INTO case_budgets (tenant, case_id, cap_usd, tier_cap_usd, updated_at) VALUES (@tenant, @case, @cap, @cap, @now) ON CONFLICT DO NOTHING", tx)
            .With("tenant", tenant).With("case", caseId).With("cap", cap).With("now", now))
        {
            await ensure.ExecuteNonQueryAsync(cancellationToken);
        }
        await using NpgsqlCommand select = Db.Command(connection,
            "SELECT tier, cap_usd, tier_cap_usd, spent_usd, reserved_usd FROM case_budgets WHERE tenant = @tenant AND case_id = @case FOR UPDATE", tx)
            .With("tenant", tenant).With("case", caseId);
        await using NpgsqlDataReader r = await select.ExecuteReaderAsync(cancellationToken);
        await r.ReadAsync(cancellationToken);
        RiskTier? tier = r.IsDBNull(0) ? null : Enum.Parse<RiskTier>(r.GetString(0));
        return new CaseBudget(tenant, caseId, tier, r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4));
    }

    private async Task<TenantDailySpend> LockDayAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string tenant, DateOnly day, CancellationToken cancellationToken)
    {
        await using (NpgsqlCommand ensure = Db.Command(connection,
            "INSERT INTO tenant_daily_spend (tenant, day) VALUES (@tenant, @day) ON CONFLICT DO NOTHING", tx).With("tenant", tenant).With("day", day))
        {
            await ensure.ExecuteNonQueryAsync(cancellationToken);
        }
        await using NpgsqlCommand select = Db.Command(connection,
            """
            SELECT d.committed_usd, d.reserved_usd, b.daily_budget_usd
            FROM tenant_daily_spend d LEFT JOIN tenant_budgets b ON b.tenant = d.tenant
            WHERE d.tenant = @tenant AND d.day = @day FOR UPDATE OF d
            """, tx)
            .With("tenant", tenant).With("day", day);
        await using NpgsqlDataReader r = await select.ExecuteReaderAsync(cancellationToken);
        await r.ReadAsync(cancellationToken);
        decimal budget = !r.IsDBNull(2) ? r.GetDecimal(2)
            : options.Value.TenantDailyBudgetsUsd.TryGetValue(tenant, out decimal configured) ? configured : options.Value.DefaultTenantDailyBudgetUsd;
        return new TenantDailySpend(tenant, day, budget, r.GetDecimal(0), r.GetDecimal(1));
    }
}
