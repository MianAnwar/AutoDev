using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>
/// Every case state from spec Section 4.3: 16 active states, the two overlays (Paused, Parked) that remember the
/// prior state, and the 11 terminal states. Serialized by name so history payloads stay readable and reorder-safe.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CaseStateName>))]
public enum CaseStateName
{
    // Active (Section 4.3)
    Received,
    Triaging,
    AwaitingClarification,
    AwaitingDuplicateConfirmation,
    /// <summary>Investigating in mode bug, feature or shadow (see <see cref="InvestigationMode"/>).</summary>
    Investigating,
    Planning,
    AwaitingApproval,
    AwaitingRepoLease,
    Implementing,
    Verifying,
    AwaitingScopeApproval,
    AwaitingBudgetApproval,
    Publishing,
    InReview,
    Revising,
    /// <summary>A human owns the next decision.</summary>
    Escalated,

    // Overlays: both remember the prior state.
    /// <summary>Kill switch K2/K3 or an operator pause.</summary>
    Paused,
    /// <summary>Infrastructure retries exhausted or a non-retryable fault, with a <see cref="ParkReason"/>.</summary>
    Parked,

    // Terminal
    /// <summary>Merged.</summary>
    Completed,
    ClosedUnmerged,
    ProposalOnly,
    Rejected,
    Duplicate,
    OutOfScope,
    Stale,
    HandedOff,
    Cancelled,
    Abandoned,
    /// <summary>An L0 shadow run finished.</summary>
    Observed,
}
