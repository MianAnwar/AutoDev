using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>
/// Gate life cycle (spec Sections 4.6 and 11.3). A gate starts <see cref="Open"/> and closes exactly once.
/// <see cref="Decided"/> closes Escalation and DuplicateConfirmation gates, whose decisive <see cref="DecisionKind"/> is in the decisions.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<GateStatus>))]
public enum GateStatus
{
    Open,
    Approved,
    Rejected,
    ChangesRequested,
    Answered,
    Decided,
    Expired,
    Withdrawn,
}
