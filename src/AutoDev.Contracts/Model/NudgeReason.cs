using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Why a case was nudged. A nudge only wakes the case; the case re-checks state through activities.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<NudgeReason>))]
public enum NudgeReason
{
    /// <summary>The LLM breaker closed; Parked(LlmUnavailable) cases resume in jittered batches.</summary>
    BreakerClosed,
    /// <summary>Tenant midnight or an APO-approved extension; Parked(BudgetPaused) cases resume.</summary>
    BudgetReset,
    /// <summary><c>OpsSweeperWorkflow</c> found <c>NotificationDebt</c> to reconcile.</summary>
    NotificationDebt,
    /// <summary><c>OpsSweeperWorkflow</c> found a stall.</summary>
    Stalled,
    /// <summary>A parked case is due for escalation after 1 business day.</summary>
    ParkedOverdue,
}
