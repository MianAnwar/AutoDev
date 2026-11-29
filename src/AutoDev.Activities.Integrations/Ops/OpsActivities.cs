using System.Text;
using AutoDev.Activities.Integrations.Control;
using AutoDev.Activities.Integrations.Ingest;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Ledger;
using AutoDev.Data.Outbound;
using Microsoft.Extensions.Logging;

namespace AutoDev.Activities.Integrations.Ops;

/// <summary>
/// Batch work of the operations workflows (spec Sections 4.2, 6.4, 7.6, 8.8, 10.5): the sweeper's visibility query,
/// retention, hourly ledger anchors and the daily chain recompute. Activities whose data sources are not built yet throw
/// <c>TODO(spec ...)</c>.
/// </summary>
public sealed class OpsActivities(
    ICaseVisibility visibility,
    IArtifactStore store,
    ILedgerStore ledger,
    LedgerAnchorService anchors,
    IOutboundPostStore posts,
    GuardrailService guardrails,
    TimeProvider time,
    ILogger<OpsActivities> logger) : IOpsActivities
{
    /// <summary>Artifacts purged per batch, and batches per run.</summary>
    public const int PurgeBatch = 500, MaxBatches = 20;

    /// <summary>Outbound posts read per page by the PHI sweep.</summary>
    public const int SweepPage = 500;

    /// <summary>States where the case waits on platform work, so a long dwell is a stall (human waits are not).</summary>
    public static readonly IReadOnlySet<CaseStateName> WorkingStates = new HashSet<CaseStateName>
    {
        CaseStateName.Received, CaseStateName.Triaging, CaseStateName.Investigating, CaseStateName.Planning, CaseStateName.Implementing,
        CaseStateName.Verifying, CaseStateName.Publishing, CaseStateName.Revising,
    };

    /// <inheritdoc />
    public async Task<SweepResult> FindCasesNeedingAttentionAsync(SweepRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        DateTimeOffset stallBefore = request.Now - request.StallAfter, parkedBefore = request.Now - request.ParkedEscalateAfter;
        var items = new List<SweepItem>();
        await foreach (OpenCase c in visibility.ListCandidatesAsync(stallBefore < parkedBefore ? parkedBefore : stallBefore, ct))
        {
            if (c.State == CaseStateName.Parked && c.StateEnteredAt < parkedBefore) items.Add(Item(c, SweepFinding.ParkedOverdue));
            else if (WorkingStates.Contains(c.State) && c.StateEnteredAt < stallBefore) items.Add(Item(c, SweepFinding.Stalled));
            if (c.NotificationDebt) items.Add(Item(c, SweepFinding.NotificationDebt));
        }
        return new SweepResult(items);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Pages the outbound-post store for the window and re-scans, with the current outbound DLP policy, the clean artifact
    /// each post was rendered from. A hit is <c>phi.egressed</c>, which trips K2 through the guardrail service.
    /// </remarks>
    public async Task<PhiSweepResult> SweepOutboundPhiAsync(PhiSweepRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        int scanned = 0, hits = 0;
        bool tripped = false;
        var cases = new SortedSet<string>(StringComparer.Ordinal);
        var casePhi = new Dictionary<string, bool>(StringComparer.Ordinal);
        long after = 0;
        IReadOnlyList<OutboundPostEntry> page;
        do
        {
            page = await posts.ListAsync(request.Tenant, request.From, request.To, after, SweepPage, ct);
            foreach (OutboundPost post in page.Select(e => e.Post))
            {
                // TODO(spec §6.4): re-read the live post by its Location (chat history, Jira comment, GitHub comment) to scan
                // posts without a source artifact and to detect edits through ContentSha256.
                if (post.ContentRef is not { } source) continue;
                scanned++;
                string text = Encoding.UTF8.GetString(await store.GetContentAsync(source, ct));
                if (!casePhi.TryGetValue(post.CaseId, out bool phi))
                    casePhi[post.CaseId] = phi = await ledger.CaseHadPhiAsync(request.Tenant, post.CaseId, ct);
                if (OutboundDlp.BlockingTypes(post.Target, text, phi).Count == 0) continue;
                hits++;
                cases.Add(post.CaseId);
                logger.PhiEgressed(post.CaseId);
                GuardrailVerdict verdict = await guardrails.RecordAsync(new GuardrailEventRequest(request.Tenant, post.CaseId, GuardrailEventType.PhiEgressed,
                    $"phi-sweep:{post.EventKey}", time.GetUtcNow()), ct);
                tripped |= verdict.KillSwitchTripped;
            }
            if (page.Count > 0) after = page[^1].Sequence;
        }
        while (page.Count == SweepPage);
        logger.PhiSweepFinished(request.Tenant, scanned, hits);
        return new PhiSweepResult(scanned, hits, cases.ToList(), tripped);
    }

    /// <inheritdoc />
    public async Task<RetentionReport> ApplyRetentionAsync(RetentionRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        int purged = 0;
        if (!request.DryRun)
        {
            for (int batch = 0; batch < MaxBatches; batch++)
            {
                int n = await store.PurgeExpiredAsync(request.Tenant, DateOnly.FromDateTime(request.Now.UtcDateTime), PurgeBatch, ct);
                purged += n;
                if (n < PurgeBatch) break;
            }
        }
        // TODO(spec §6.4): purge prior blob versions and soft-deleted blobs, count WORM and legal-hold items kept, and list
        // autodev/* fork branches without a PR after 30 days for owner approval (needs a fork branch listing).
        return new RetentionReport(purged, 0, 0, [], []);
    }

    /// <inheritdoc />
    // TODO(spec §7.6): the probe posts through the ingress probe channel (G4) and waits for the card; not built yet.
    public Task<ProbeResult> RunSyntheticProbeAsync(ProbeRequest request) =>
        throw new NotImplementedException("TODO(spec §7.6): synthetic probe through ingress");

    /// <inheritdoc />
    public async Task<LedgerAnchorResult> AnchorLedgerAsync(LedgerAnchorRequest request)
    {
        LedgerAnchor? anchor = await anchors.AnchorAsync(request.Tenant, request.Hour, ActivityFailures.Token);
        return anchor is null ? new LedgerAnchorResult(false, 0, null) : new LedgerAnchorResult(true, anchor.Seq, anchor.Hash);
    }

    /// <inheritdoc />
    public async Task<LedgerVerification> VerifyLedgerChainAsync(LedgerVerifyRequest request)
    {
        LedgerVerification result = await ledger.VerifyAsync(request.Tenant, ActivityFailures.Token);
        if (!result.Valid) logger.LedgerChainInvalid(request.Tenant, result.FirstInvalidSeq ?? 0, result.Reason ?? "unknown");
        return result;
    }

    /// <inheritdoc />
    // TODO(spec §4.2): the 14-day revert watch needs merged-PR and revert-commit reads per tenant; not built yet.
    public Task<OutcomeSweepResult> CollectOutcomeMetricsAsync(OutcomeSweepRequest request) =>
        throw new NotImplementedException("TODO(spec §4.2): outcome revert watch");

    private static SweepItem Item(OpenCase c, SweepFinding finding) => new(c.WorkflowId, c.CaseId, finding, c.State, c.StateEnteredAt);
}
