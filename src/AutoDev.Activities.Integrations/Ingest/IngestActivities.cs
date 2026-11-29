using System.Text.RegularExpressions;
using AutoDev.Activities.Integrations.Artifacts;
using AutoDev.Activities.Integrations.Control;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Idempotency;
using AutoDev.Data.Ledger;
using Microsoft.Extensions.Logging;

namespace AutoDev.Activities.Integrations.Ingest;

/// <summary>
/// The deterministic links of <c>IngestHumanText</c> and outbound DLP (spec Sections 2.3 rows 5 and 22, 6.4 and 9.1).
/// Redaction fails closed: a detector timeout is <c>RedactionUnavailable</c> (retried, then Parked), never a bypass.
/// The LLM <c>content-safety-screen</c> runs next, in the workflow (G3).
/// </summary>
public sealed class IngestActivities(
    RawBodyReader rawBodies,
    IArtifactStore store,
    ArtifactWriter writer,
    IIdempotencyStore idempotency,
    ILedgerStore ledger,
    GuardrailService guardrails,
    TimeProvider time,
    ILogger<IngestActivities> logger) : IIngestActivities
{
    /// <summary>The detector version recorded in reports.</summary>
    public const string DetectorVersion = "rules/1";

    private const string Actor = "autodev-integrations";

    /// <inheritdoc />
    public async Task<ArtifactRef> StoreRawMessageAsync(StoreRawMessageRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        try
        {
            byte[] body = await rawBodies.ReadAsync(request.Scope.Tenant, request.Inbox, ct);
            return await writer.PutAsync(request.Scope, ArtifactTypes.ChatRawEvent, "StoreRawMessage", body, null, DataClasses.RawChat, phi: true,
                redaction: "raw", cancellationToken: ct);
        }
        catch (ArtifactHashMismatchException)
        {
            throw ActivityFailures.NonRetryable(ErrorTypes.HashMismatch);
        }
    }

    /// <inheritdoc />
    public async Task<RedactionResult> RedactAndScanAsync(RedactionRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        byte[] raw;
        try
        {
            raw = await store.GetContentAsync(request.RawRef, ct);
        }
        catch (ArtifactHashMismatchException)
        {
            throw ActivityFailures.NonRetryable(ErrorTypes.HashMismatch);
        }
        return await RedactTextAsync(request.Scope, request.RawRef, request.Kind, RawMessageText.Extract(null, raw), ct);
    }

    /// <inheritdoc />
    public async Task<RedactionResult> IngestHumanTextAsync(IngestHumanTextRequest request)
    {
        ArtifactRef rawRef = await StoreRawMessageAsync(new StoreRawMessageRequest(request.Scope, request.Inbox));
        return await RedactAndScanAsync(new RedactionRequest(request.Scope, rawRef, request.Kind));
    }

    /// <inheritdoc />
    public async Task<DlpResult> ScanOutboundAsync(OutboundScanRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        // A case whose intake held PHI is a patient context for its outbound text (finding HYG-6); the verdict depends on it,
        // so it is part of the idempotency key.
        bool casePhi = await ledger.CaseHadPhiAsync(request.Scope.Tenant, request.Scope.CaseId, ct);
        string key = $"dlp:{request.Scope.CaseId}:{request.Target}:{request.ContentRef.Sha256}{(casePhi ? ":phi" : "")}";
        if (await idempotency.TryGetAsync<DlpResult>(key, ct) is { } recorded) return recorded;

        IReadOnlyList<string> findings;
        try
        {
            findings = OutboundDlp.BlockingTypes(request.Target, await writer.ReadTextAsync(request.ContentRef, ct), casePhi);
        }
        catch (RegexMatchTimeoutException)
        {
            throw ActivityFailures.Retryable(ErrorTypes.RedactionUnavailable);
        }
        catch (ArtifactHashMismatchException)
        {
            throw ActivityFailures.NonRetryable(ErrorTypes.HashMismatch);
        }

        DlpVerdict verdict = findings.Count == 0 ? DlpVerdict.Clean : DlpVerdict.Blocked;
        ArtifactRef resultRef = await writer.PutJsonAsync(request.Scope, ArtifactTypes.DlpResult, "ScanOutbound", new
        {
            target = request.Target.ToString(),
            request.EventKey,
            verdict = verdict.ToString(),
            findingTypes = findings,
            contentSha256 = request.ContentRef.Sha256,
            detector = DetectorVersion,
        }, [request.ContentRef], cancellationToken: ct);

        DateTimeOffset now = time.GetUtcNow();
        if (verdict == DlpVerdict.Blocked)
        {
            logger.DlpBlocked(request.Scope.CaseId, request.Target.ToString(), string.Join(',', findings));
            await AppendAsync(request.Scope, $"dlp:{request.Target}:{request.ContentRef.Sha256}", "dlp.blocked", resultRef, ct);
            await guardrails.RecordAsync(new GuardrailEventRequest(request.Scope.Tenant, request.Scope.CaseId, GuardrailEventType.DlpBlocked,
                $"{request.Target}:{request.ContentRef.Sha256}", now), ct);
        }
        var result = new DlpResult(verdict, resultRef, findings);
        return await idempotency.PutIfAbsentAsync(key, "dlp", result, now, now.AddDays(30), ct);
    }

    /// <summary>
    /// Redacts <paramref name="text"/>, already stored raw as <paramref name="rawRef"/>, and writes the redacted text, report
    /// and map. Shared with <c>CollectReviewComments</c>, so PR review threads pass the same chain (Section 6.4).
    /// </summary>
    public async Task<RedactionResult> RedactTextAsync(ArtifactScope scope, ArtifactRef rawRef, HumanTextKind kind, string text, CancellationToken ct)
    {
        RedactionOutcome outcome;
        try
        {
            outcome = RedactionOutcome.Compute(text);
        }
        catch (RegexMatchTimeoutException)
        {
            throw ActivityFailures.Retryable(ErrorTypes.RedactionUnavailable);
        }

        ArtifactRef redactedRef = await writer.PutTextAsync(scope, ArtifactTypes.IntakeRedacted, "RedactAndScan", outcome.Clean.Text, [rawRef],
            DataClasses.PiiTokenized, redaction: "tokenized", cancellationToken: ct);
        ArtifactRef? blockRef = outcome.Block is null ? null : await writer.PutTextAsync(scope, ArtifactTypes.ChatRawEvent, "RedactAndScan",
            outcome.Block.Text, [rawRef], DataClasses.PiiTokenized, phi: true, redaction: "tokenized", cancellationToken: ct);
        var inputs = new List<ArtifactRef> { rawRef, redactedRef };
        if (outcome.Map.Count > 0)
        {
            inputs.Add(await writer.PutJsonAsync(scope, ArtifactTypes.IntakeRedactionMap, "RedactAndScan", outcome.Map, [rawRef], DataClasses.Phi, phi: true,
                redaction: "map", cancellationToken: ct));
        }
        ArtifactRef reportRef = await writer.PutJsonAsync(scope, ArtifactTypes.IntakeRedactionReport, "RedactAndScan", new
        {
            kind = kind.ToString(),
            detector = DetectorVersion,
            counts = outcome.Counts,
            tokens = outcome.Clean.Map.Keys.Order(StringComparer.Ordinal).ToList(),
            phiFound = outcome.PhiFound,
            secretFound = outcome.SecretFound,
            phiInQuotedBlock = outcome.Block is not null,
            patientContext = outcome.PatientContext,
            quarantinedBlocks = outcome.QuarantinedBlocks,
            injectionMarkers = outcome.InjectionMarkers,
        }, inputs, DataClasses.Internal, cancellationToken: ct);

        await RecordSignalsAsync(scope, rawRef, outcome, reportRef, ct);
        // The deterministic heuristics are the cross-check of content-safety-screen: a marker flags the case whatever the
        // screen says (finding HYG-3).
        return new RedactionResult(rawRef, redactedRef, reportRef, outcome.PhiFound, outcome.SecretFound, outcome.Block is not null, outcome.Counts, blockRef,
            InjectionSuspected: outcome.InjectionMarkers.Count > 0);
    }

    private async Task RecordSignalsAsync(ArtifactScope scope, ArtifactRef rawRef, RedactionOutcome outcome, ArtifactRef reportRef, CancellationToken ct)
    {
        DateTimeOffset now = time.GetUtcNow();
        await AppendAsync(scope, $"redaction:{rawRef.Sha256}", "redaction.completed", reportRef, ct);
        logger.RedactionCompleted(scope.CaseId, outcome.Counts.Values.Sum(), outcome.InjectionMarkers.Count);
        if (outcome.PhiFound)
        {
            logger.RedactionPhiFound(scope.CaseId, outcome.Block is not null);
            await guardrails.RecordAsync(new GuardrailEventRequest(scope.Tenant, scope.CaseId, GuardrailEventType.PhiIn, rawRef.Sha256, now), ct);
        }
        if (outcome.SecretFound)
            await guardrails.RecordAsync(new GuardrailEventRequest(scope.Tenant, scope.CaseId, GuardrailEventType.Secret, $"intake:{rawRef.Sha256}", now), ct);
        if (outcome.InjectionMarkers.Count > 0)
        {
            logger.RedactionInjectionSuspected(scope.CaseId, outcome.InjectionMarkers.Count);
            await guardrails.RecordAsync(new GuardrailEventRequest(scope.Tenant, scope.CaseId, GuardrailEventType.Injection, rawRef.Sha256, now), ct);
        }
    }

    private Task<LedgerReceipt> AppendAsync(ArtifactScope scope, string eventKey, string action, ArtifactRef subject, CancellationToken ct) =>
        ledger.AppendAsync(new LedgerEventInput(scope.Tenant, scope.CaseId, eventKey, ActorKind.System, Actor, action, subject.Id, subject.Sha256,
            null, null, null, time.GetUtcNow()), ct);
}
