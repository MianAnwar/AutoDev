using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Artifacts;

/// <summary>Retention classes from spec Section 6.4.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RetentionClass>))]
public enum RetentionClass
{
    /// <summary>Raw chat events, redaction maps and PHI blocks in <c>restricted</c>: 30 days unless a legal hold applies.</summary>
    [JsonStringEnumMemberName("raw")]
    Raw,
    /// <summary><c>error.detail</c> in <c>restricted</c>: 30 days.</summary>
    [JsonStringEnumMemberName("error-detail")]
    ErrorDetail,
    /// <summary>Redacted case artifacts and manifests: 1 year.</summary>
    [JsonStringEnumMemberName("case-artifact")]
    CaseArtifact,
    /// <summary>Agent transcripts and <c>llm.exchange</c> in <c>restricted</c>: 1 year.</summary>
    [JsonStringEnumMemberName("transcript")]
    Transcript,
    /// <summary>Approvals, policy decisions and ledger anchors (WORM): 7 years.</summary>
    [JsonStringEnumMemberName("governance")]
    Governance,
    /// <summary>Replays and eval runs: 90 days.</summary>
    [JsonStringEnumMemberName("replay")]
    Replay,
}
