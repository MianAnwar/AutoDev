using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Why a case is Parked (spec Sections 4.3 and 10.5). Map failures with <c>ParkReasons.FromErrorType</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ParkReason>))]
public enum ParkReason
{
    /// <summary>Retries exhausted or a non-retryable fault with no more specific reason.</summary>
    InfrastructureFault,
    /// <summary>The per-model breaker is open; auto-resumes in jittered batches when it closes.</summary>
    LlmUnavailable,
    /// <summary>An Anthropic workspace spend limit (non-retryable 429); on-call paged.</summary>
    SpendLimit,
    /// <summary>The tenant daily budget is exhausted; resumes at tenant midnight or after an APO extension.</summary>
    BudgetPaused,
    /// <summary>Outbound DLP blocked a write; privacy review.</summary>
    DlpBlocked,
    /// <summary>The PHI, PII or secret detector is down; redaction fails closed.</summary>
    RedactionUnavailable,
    /// <summary>An LLM step or agent refused to run because a kill switch is engaged.</summary>
    KillSwitchEngaged,
}
