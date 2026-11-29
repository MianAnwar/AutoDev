using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Budget;
using AutoDev.Data.Idempotency;
using AutoDev.Data.Ledger;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Temporalio.Activities;
using Temporalio.Exceptions;

namespace AutoDev.Activities.FinOps;

/// <summary>
/// Cost reconciliation and Claude key rotation on <c>autodev.finops</c> (spec Section 10.10). This pool alone holds the
/// Admin API key; every use is a ledger event.
/// </summary>
public sealed class FinOpsActivities(
    IAdminKeyProvider adminKeys,
    IClaudeCostClient costs,
    IBudgetLedger budgets,
    IArtifactStore artifacts,
    IIdempotencyStore idempotency,
    ILedgerStore ledger,
    IOptions<FinOpsOptions> options,
    TimeProvider time,
    ILogger<FinOpsActivities> logger) : IFinOpsActivities
{
    private const string Actor = "autodev-finops";

    /// <summary>The producer version recorded in cost report manifests.</summary>
    public const string ProducerVersion = "1.0.0";

    /// <inheritdoc />
    public async Task<CostReport> FetchClaudeCostReportAsync(CostReportRequest request)
    {
        CancellationToken ct = Token;
        string key = await UseAdminKeyAsync(request.Tenant, $"cost-report:{request.Day:yyyy-MM-dd}", ct);
        try
        {
            decimal billed = await costs.GetBilledUsdAsync(key, request.Day, ct);
            var report = new CostReport(request.Tenant, request.Day, billed, CostReportSource.LegacyCostReport);
            return report with { ReportRef = await StoreReportAsync(report, ct) };
        }
        catch (CostReportException e)
        {
            throw new ApplicationFailureException(e.ErrorType, e.ErrorType, nonRetryable: !e.Retryable);
        }
    }

    /// <inheritdoc />
    public async Task<CostReconciliation> ReconcileCostLedgerAsync(CostReconciliationRequest request)
    {
        CancellationToken ct = Token;
        string idempotencyKey = $"finops:reconcile:{request.Tenant}:{request.Day:yyyy-MM-dd}";
        if (await idempotency.TryGetAsync<CostReconciliation>(idempotencyKey, ct) is { } done) return done;

        // Reservations that never committed (timeout, lost worker) are committed in full, then corrected by this run.
        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset dayEnd = new(request.Day.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        DateTimeOffset staleBefore = now - options.Value.StaleHoldAge < dayEnd ? now - options.Value.StaleHoldAge : dayEnd;
        int corrected = await budgets.CommitStaleHoldsAsync(staleBefore, now, ct);

        decimal ledgerUsd = (await budgets.GetTenantDayAsync(request.Tenant, request.Day, ct)).CommittedUsd;
        decimal drift = CostReconciler.DriftPercent(ledgerUsd, request.Report.BilledUsd);
        bool alert = CostReconciler.ShouldAlert(drift, options.Value.DriftAlertPercent);
        var result = new CostReconciliation(ledgerUsd, request.Report.BilledUsd, drift, alert, corrected);

        logger.CostReconciled(request.Tenant, request.Day, ledgerUsd, request.Report.BilledUsd, drift);
        if (alert) logger.DriftAlert(request.Tenant, request.Day, drift);
        await ledger.AppendAsync(new LedgerEventInput(request.Tenant, null, idempotencyKey, ActorKind.System, Actor, "finops.reconciled", $"{request.Day:yyyy-MM-dd}",
            LedgerHasher.Sha256Hex($"{ledgerUsd}|{request.Report.BilledUsd}|{drift}|{corrected}"), null, null, null, now), ct);
        return await idempotency.PutIfAbsentAsync(idempotencyKey, "finops", result, now, now.AddDays(400), ct);
    }

    /// <inheritdoc />
    // TODO(spec §3.1): creating and revoking workspace API keys through the Admin API is unverified (no documented create
    // endpoint was confirmed); rotation stays a manual, ledgered runbook until it is.
    public Task<KeyRotationResult> RotateClaudeApiKeyAsync(KeyRotationRequest request) =>
        throw new NotImplementedException("TODO(spec §3.1): Admin API key rotation is unverified");

    // The report belongs to no case: it is a tenant-level finops.cost_report for its UTC day (Section 10.10).
    private async Task<ArtifactRef> StoreReportAsync(CostReport report, CancellationToken ct)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            report.Tenant,
            day = report.Day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            report.BilledUsd,
            currency = "USD",
            source = report.Source.ToString(),
        }, ArtifactJson.Options);
        var write = new ArtifactWrite(ArtifactScope.ForTenant(report.Tenant, TenantAreas.FinOps, report.Day), ArtifactTypes.FinOpsCostReport,
            new ManifestProducer("activity", "FetchClaudeCostReport", ProducerVersion), time.GetUtcNow());
        return (await artifacts.PutAsync(write, body, ct)).Ref;
    }

    // Every Admin key use is ledgered before the call (Section 10.10); the key never leaves this method's caller.
    private async Task<string> UseAdminKeyAsync(string tenant, string purpose, CancellationToken ct)
    {
        string use = ActivityExecutionContext.HasCurrent
            ? $"{ActivityExecutionContext.Current.Info.WorkflowId}:{ActivityExecutionContext.Current.Info.ActivityId}:{ActivityExecutionContext.Current.Info.Attempt}"
            : Guid.NewGuid().ToString("N");
        await ledger.AppendAsync(new LedgerEventInput(tenant, null, $"finops:admin-key:{purpose}:{use}", ActorKind.System, Actor, "finops.admin_key.used", purpose,
            null, null, null, null, time.GetUtcNow()), ct);
        logger.AdminKeyUsed(tenant, purpose);
        return await adminKeys.GetAsync(tenant, ct);
    }

    private static CancellationToken Token => ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : CancellationToken.None;
}
