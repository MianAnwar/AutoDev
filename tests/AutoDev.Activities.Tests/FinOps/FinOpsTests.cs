using System.Text.Json;
using AutoDev.Activities.FinOps;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using AutoDev.Data.Budget;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Tests.FinOps;

/// <summary>Cost reconciliation math and the ledgered Admin key (spec Section 10.10: alert over 5% drift).</summary>
public sealed class FinOpsTests
{
    private readonly TestStores _stores = new();
    private readonly FakeClaudeCostClient _costs = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Day = new(2026, 11, 3);

    private FinOpsActivities Activities() => new(new ConfiguredAdminKeyProvider(Options.Create(new FinOpsOptions { AdminKey = "test-admin-key" })), _costs,
        _stores.Budgets, _stores.Artifacts, _stores.Idempotency, _stores.Ledger, Options.Create(new FinOpsOptions()), _stores.Time, NullLogger<FinOpsActivities>.Instance);

    [Theory]
    [InlineData(100, 100, 0)]
    [InlineData(105, 100, 5)]
    [InlineData(94.5, 100, 5.5)]
    [InlineData(0, 0, 0)]
    [InlineData(3, 0, 100)]
    [InlineData(340.1234, 341, 0.26)]
    public void DriftIsAPercentageOfTheBill(decimal ledger, decimal billed, decimal expected) => Assert.Equal(expected, CostReconciler.DriftPercent(ledger, billed));

    [Theory]
    [InlineData(5, false)]
    [InlineData(5.01, true)]
    public void AlertsOnlyAboveTheThreshold(decimal drift, bool alert) => Assert.Equal(alert, CostReconciler.ShouldAlert(drift, 5m));

    [Fact]
    public async Task ReconciliationCommitsStaleHoldsComparesAndRunsOncePerDay()
    {
        DateTimeOffset now = new(2026, 11, 3, 10, 0, 0, TimeSpan.Zero);
        BudgetHold committed = await _stores.Budgets.ReserveAsync(new BudgetReservation(TestStores.Tenant, TestStores.CaseId, "intake-triage", "k1", 1.00m, LlmLane.P1, now), Ct);
        await _stores.Budgets.CommitAsync(committed, new UsageCost(1000, 0, 0, 0, 100, 0.80m), now, Ct);
        await _stores.Budgets.ReserveAsync(new BudgetReservation(TestStores.Tenant, TestStores.CaseId, "solution-planner", "k2", 0.40m, LlmLane.P1, now), Ct);   // a lost worker
        _stores.Time.SetUtcNow(new DateTimeOffset(2026, 11, 4, 2, 0, 0, TimeSpan.Zero));

        CostReport report = await Activities().FetchClaudeCostReportAsync(new CostReportRequest(TestStores.Tenant, Day)) with { BilledUsd = 1.10m };
        CostReconciliation result = await Activities().ReconcileCostLedgerAsync(new CostReconciliationRequest(TestStores.Tenant, Day, report));

        Assert.Equal((1.20m, 1.10m, 1, 9.09m, true), (result.LedgerUsd, result.BilledUsd, result.CorrectedEntries, result.DriftPercent, result.AlertRaised));
        CostReconciliation again = await Activities().ReconcileCostLedgerAsync(new CostReconciliationRequest(TestStores.Tenant, Day, report with { BilledUsd = 999m }));
        Assert.Equal(result, again);

        var actions = (await _stores.Ledger.ReadAsync(TestStores.Tenant, 1, 100, Ct)).Select(e => e.Action).ToList();
        Assert.Contains("finops.admin_key.used", actions);
        Assert.Single(actions, a => a == "finops.reconciled");
    }

    [Fact]
    public async Task CostReportIsStoredAsATenantLevelArtifact()
    {
        _costs.Billed[Day] = 12.34m;
        CostReport report = await Activities().FetchClaudeCostReportAsync(new CostReportRequest(TestStores.Tenant, Day));

        ArtifactRef stored = Assert.IsType<ArtifactRef>(report.ReportRef);
        Assert.Equal(ArtifactTypes.FinOpsCostReport, stored.Type);
        ArtifactManifest manifest = (await _stores.Artifacts.GetManifestAsync(stored.Id, Ct))!;
        Assert.Equal((ArtifactScope.TenantLevelCaseId, TenantAreas.FinOps), (manifest.CaseId, manifest.Phase));
        using JsonDocument body = JsonDocument.Parse(await _stores.Artifacts.GetContentAsync(stored, Ct));
        Assert.Equal((12.34m, "2026-11-03"), (body.RootElement.GetProperty("billedUsd").GetDecimal(), body.RootElement.GetProperty("day").GetString()));
        // Fetching the same day again returns the same content-addressed report.
        Assert.Equal(stored, (await Activities().FetchClaudeCostReportAsync(new CostReportRequest(TestStores.Tenant, Day))).ReportRef);
    }

    [Fact]
    public void CostReportAmountsAreCentsOfUsd()
    {
        using JsonDocument page = JsonDocument.Parse(Golden.Fixture("finops/cost-report-page.json"));
        Assert.Equal(123.45m + 6.78m, ClaudeCostReportClient.SumUsd(page.RootElement));
    }

    [Fact]
    public async Task KeyRotationIsAnExplicitTodo() =>
        Assert.Contains("TODO(spec", (await Assert.ThrowsAsync<NotImplementedException>(() => Activities().RotateClaudeApiKeyAsync(new KeyRotationRequest(TestStores.Tenant, "default")))).Message,
            StringComparison.Ordinal);
}
