using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Budget;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Integrations.Control;

/// <summary>
/// External control inputs, read by workflows only through these activities (spec Sections 4.6, 4.9, 8.7, 10.10):
/// kill switches in scope, policy version, trusted keys, the case budget and automatic guardrail trips.
/// </summary>
public sealed class ControlActivities(
    IKillSwitchStore killSwitches,
    IBudgetLedger budgets,
    ILedgerStore ledger,
    GuardrailService guardrails,
    IOptionsMonitor<ControlOptions> options,
    LocalSigners localSigners,
    TimeProvider time) : IControlActivities
{
    /// <inheritdoc />
    public async Task<ControlState> GetControlStateAsync(ControlStateRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        DateTimeOffset now = time.GetUtcNow();
        ControlOptions o = options.CurrentValue;
        IReadOnlyList<KillSwitchState> engaged = KillSwitchScopes.Applicable(await killSwitches.GetActiveAsync(ct), request);
        TenantDailySpend day = await budgets.GetTenantDayAsync(request.Tenant, BudgetRules.Day(now), ct);
        // TODO(spec §8.7): FlagsStale needs the App Configuration provider's last successful refresh time; it is false until the
        // provider is wired by the hosts (integration phase).
        return new ControlState(engaged, o.PolicyVersion, new ArtifactRef(o.ConfigSnapshotId, o.ConfigSnapshotSha256, "config.snapshot"), o.LlmBreakerOpen,
            day.State(), FlagsStale: false, now);
    }

    /// <inheritdoc />
    public Task<TrustedKeys> GetTrustedKeysAsync(TrustedKeysRequest request) =>
        Task.FromResult(new TrustedKeys([.. options.CurrentValue.TrustedKeys, .. localSigners.TrustedKeys]));

    /// <inheritdoc />
    public Task<CaseBudget> GetCaseBudgetAsync(CaseBudgetRequest request) =>
        budgets.GetCaseBudgetAsync(request.Tenant, request.CaseId, time.GetUtcNow(), ActivityFailures.Token);

    /// <inheritdoc />
    public async Task<CaseBudget> AdjustCaseBudgetAsync(CaseBudgetAdjustment adjustment)
    {
        CancellationToken ct = ActivityFailures.Token;
        CaseBudget budget = await budgets.AdjustCaseBudgetAsync(adjustment, time.GetUtcNow(), ct);
        await ledger.AppendAsync(new LedgerEventInput(adjustment.Tenant, adjustment.CaseId, $"budget:{adjustment.EventKey}", ActorKind.System, "autodev-integrations",
            "budget.adjusted", adjustment.GateId ?? WorkflowIds.Case(adjustment.CaseId), LedgerHasher.Sha256Hex($"{adjustment.Reason}|{adjustment.NewCapUsd}"),
            null, null, null, time.GetUtcNow()), ct);
        return budget;
    }

    /// <inheritdoc />
    public Task<GuardrailVerdict> RecordGuardrailEventAsync(GuardrailEventRequest request) => guardrails.RecordAsync(request, ActivityFailures.Token);
}
