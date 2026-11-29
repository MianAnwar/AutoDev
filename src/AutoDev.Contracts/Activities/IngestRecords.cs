using System.Text.Json.Serialization;
using AutoDev.Contracts.Artifacts;

// Request and response records of IIngestActivities: the redaction links of IngestHumanText and outbound DLP
// (spec Sections 2.2, 2.3 rows 5 and 22, 6.4). Redaction fails closed; it is never bypassed.
namespace AutoDev.Contracts.Activities;

/// <summary>Which human-supplied text is being ingested (every one passes the same chain).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HumanTextKind>))]
public enum HumanTextKind
{
    FirstMessage,
    ClarificationAnswer,
    GateComment,
    WrittenReason,
    OperatorGuidance,
    PrReviewComment,
    Attachment,
}

/// <summary>Input of <c>StoreRawMessage</c>: registers the raw body as a case <c>chat.raw_event</c> in <c>restricted</c>.</summary>
public sealed record StoreRawMessageRequest(ArtifactScope Scope, InboxRef Inbox);

/// <summary>Input of <c>RedactAndScan</c>.</summary>
public sealed record RedactionRequest(ArtifactScope Scope, ArtifactRef RawRef, HumanTextKind Kind);

/// <summary>Input of <c>IngestHumanText</c>: <c>StoreRawMessage</c> plus <c>RedactAndScan</c> in one activity.</summary>
public sealed record IngestHumanTextRequest(ArtifactScope Scope, InboxRef Inbox, HumanTextKind Kind);

/// <summary>
/// Result of <c>RedactAndScan</c> and <c>IngestHumanText</c>. The workflow runs <c>content-safety-screen</c> on
/// <paramref name="RedactedRef"/> next; only then may the text become an artifact or model input.
/// </summary>
/// <param name="PhiInQuotedBlock">PHI inside a forwarded or pasted block: the whole block stays in <c>restricted</c>.</param>
/// <param name="EntityCounts">Counts by entity type, never values.</param>
/// <param name="RestrictedBlockRef">The quarantined block in <c>restricted</c>, when one was split off.</param>
/// <param name="InjectionSuspected">The deterministic injection heuristics matched (the cross-check of
/// <c>content-safety-screen</c>, Section 5.2). It can only raise risk: the case is then injection-flagged whatever the
/// screen says (review finding HYG-3).</param>
public sealed record RedactionResult(
    ArtifactRef RawRef,
    ArtifactRef RedactedRef,
    ArtifactRef ReportRef,
    bool PhiFound,
    bool SecretFound,
    bool PhiInQuotedBlock,
    IReadOnlyDictionary<string, int> EntityCounts,
    ArtifactRef? RestrictedBlockRef = null,
    bool InjectionSuspected = false);

/// <summary>Outbound write targets re-scanned by DLP before posting.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<OutboundTarget>))]
public enum OutboundTarget
{
    ChatPost,
    JiraWrite,
    Commit,
    PrBody,
    PrComment,
}

/// <summary>Input of <c>ScanOutbound</c>.</summary>
public sealed record OutboundScanRequest(ArtifactScope Scope, OutboundTarget Target, ArtifactRef ContentRef, string EventKey);

/// <summary>DLP verdict.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DlpVerdict>))]
public enum DlpVerdict
{
    Clean,
    Blocked,
}

/// <summary>Result of <c>ScanOutbound</c> (<c>dlp.result</c>). A block parks the case for privacy review.</summary>
/// <param name="FindingTypes">Entity types found, never values.</param>
public sealed record DlpResult(DlpVerdict Verdict, ArtifactRef ResultRef, IReadOnlyList<string> FindingTypes);
