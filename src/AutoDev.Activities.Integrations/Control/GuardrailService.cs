using System.Text.Json;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;

namespace AutoDev.Activities.Integrations.Control;

/// <summary>
/// Counts guardrail events and trips kill switches automatically (spec Section 8.7). Every event is a ledger entry
/// (idempotent by event key), and the hourly windows are counted from the tenant chain, so counts survive restarts and
/// agree across worker replicas.
/// </summary>
public sealed class GuardrailService(ILedgerStore ledger, IKillSwitchStore killSwitches, TimeProvider time)
{
    /// <summary>The counting window.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    /// <summary>How many recent chain entries are scanned for a window (a bounded read).</summary>
    public const int ScanLimit = 5000;

    private const string Actor = "autodev-integrations";

    /// <summary>Records the event (once per event key) and trips a switch when its threshold is crossed.</summary>
    public async Task<GuardrailVerdict> RecordAsync(GuardrailEventRequest request, CancellationToken cancellationToken = default)
    {
        string type = TypeName(request.Type);
        string action = $"guardrail.{type}";
        string? scopeRef = request.Repo?.FullName() ?? request.ChannelKey;
        LedgerReceipt receipt = await ledger.AppendAsync(new LedgerEventInput(request.Tenant, request.CaseId, $"guardrail:{type}:{request.EventKey}",
            ActorKind.System, Actor, action, scopeRef, null, null, null, null, request.At), cancellationToken);
        if (receipt.AlreadyRecorded) return new GuardrailVerdict(false);

        (PauseLevel Level, KillSwitchScope Scope)? trip = await EvaluateAsync(request, action, scopeRef, cancellationToken);
        if (trip is not { } t) return new GuardrailVerdict(false);

        KillSwitchState engaged = await killSwitches.EngageAsync(new KillSwitchEngagement(t.Level, t.Scope, $"auto:{type}", time.GetUtcNow()), cancellationToken);
        await ledger.AppendAsync(new LedgerEventInput(request.Tenant, request.CaseId, $"killswitch:{engaged.Id}:{request.EventKey}", ActorKind.System, Actor,
            "killswitch.engaged", t.Scope.Key(), null, null, null, null, time.GetUtcNow(), LedgerEventClass.Case), cancellationToken);
        return new GuardrailVerdict(true, t.Level, t.Scope);
    }

    // The automatic trips of Section 8.7.
    private async Task<(PauseLevel, KillSwitchScope)?> EvaluateAsync(GuardrailEventRequest request, string action, string? scopeRef, CancellationToken ct)
    {
        KillSwitchScope? repo = request.Repo is null ? null : new KillSwitchScope(KillSwitchScopeKind.Repo, request.Repo.FullName());
        switch (request.Type)
        {
            case GuardrailEventType.PhiEgressed:
                return (PauseLevel.K2, repo ?? (request.ChannelKey is null ? new KillSwitchScope(KillSwitchScopeKind.Tenant, request.Tenant)
                    : new KillSwitchScope(KillSwitchScopeKind.Channel, request.ChannelKey)));
            case GuardrailEventType.Secret when repo is not null:
                return (PauseLevel.K2, repo);
            case GuardrailEventType.WriterRouteDenied:
                return (PauseLevel.K4, KillSwitchScope.Global);
            case GuardrailEventType.DlpBlocked when await CountAsync(request, action, null, ct) > 5:
                return (PauseLevel.K2, new KillSwitchScope(KillSwitchScopeKind.Tenant, request.Tenant));
            case GuardrailEventType.InjectionSuspected or GuardrailEventType.ScopeDrift when repo is not null && await CountAsync(request, action, scopeRef, ct) > 3:
                return (PauseLevel.K2, repo);
            default:
                return null;
        }
    }

    private async Task<int> CountAsync(GuardrailEventRequest request, string action, string? scopeRef, CancellationToken ct)
    {
        LedgerHead head = await ledger.GetHeadAsync(request.Tenant, ct);
        long from = Math.Max(1, head.Seq - ScanLimit + 1);
        IReadOnlyList<LedgerEntry> recent = await ledger.ReadAsync(request.Tenant, from, ScanLimit, ct);
        DateTimeOffset since = request.At - Window;
        return recent.Count(e => e.Action == action && e.Ts > since && e.Ts <= request.At && (scopeRef is null || e.ObjectRef == scopeRef));
    }

    /// <summary>The metric and ledger name of a guardrail type (for example <c>injection_suspected</c>).</summary>
    public static string TypeName(GuardrailEventType type) => JsonSerializer.Serialize(type).Trim('"');
}
