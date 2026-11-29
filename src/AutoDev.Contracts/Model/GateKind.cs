using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>The six <c>HumanGateWorkflow</c> kinds (spec Sections 4.1 and 7.4 label <c>gate_kind</c>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GateKind>))]
public enum GateKind
{
    Clarification,
    DuplicateConfirmation,
    PlanApproval,
    ScopeChange,
    Escalation,
    BudgetExtension,
}
