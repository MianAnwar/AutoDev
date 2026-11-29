using AutoDev.Contracts.Model;
using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// The redaction links of <c>IngestHumanText</c> and outbound DLP (spec Sections 2.2, 2.3 rows 5 and 22, 6.4). Every
/// human-supplied text passes <c>StoreRawMessage</c> -> <c>RedactAndScan</c> -> <c>content-safety-screen</c> (an LLM
/// step) before it becomes an artifact or model input. Detectors down: fail closed and park.
/// </summary>
[ActivityInterface(TaskQueues.Integrations, ImplementingGroups.Integrations)]
public interface IIngestActivities
{
    /// <summary>Registers the raw body (already in <c>restricted</c>) as the case's <c>chat.raw_event</c>.</summary>
    [Activity(ActivityNames.StoreRawMessage)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ArtifactIo), "content-addressed by bodySha256")]
    Task<ArtifactRef> StoreRawMessageAsync(StoreRawMessageRequest request);

    /// <summary>PHI, PII and secret detection; writes <c>intake.redacted</c> and <c>intake.redaction_report</c>.</summary>
    [Activity(ActivityNames.RedactAndScan)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Redaction), "content-addressed by the raw artifact sha256")]
    Task<RedactionResult> RedactAndScanAsync(RedactionRequest request);

    /// <summary><c>StoreRawMessage</c> plus <c>RedactAndScan</c> for one inbox ref (later human texts).</summary>
    [Activity(ActivityNames.IngestHumanText)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Redaction), "content-addressed by bodySha256")]
    Task<RedactionResult> IngestHumanTextAsync(IngestHumanTextRequest request);

    /// <summary>Re-scans an outbound text; fails closed. A block parks the case for privacy review.</summary>
    [Activity(ActivityNames.ScanOutbound)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.Redaction), "(caseId, target, content sha256)")]
    Task<DlpResult> ScanOutboundAsync(OutboundScanRequest request);
}
