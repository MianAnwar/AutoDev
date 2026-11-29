using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Every button or command a gate accepts (spec Sections 2.3 rows 8a, 23 to 23c, and 4.4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DecisionKind>))]
public enum DecisionKind
{
    Approve,
    Reject,
    RequestChanges,
    /// <summary>SEC declines implementation of a security-sensitive case: ProposalOnly.</summary>
    DeclineImplementation,
    /// <summary>A clarification answer (an inbox ref, forwarded by <c>CaseWorkflow</c>).</summary>
    Answer,
    ConfirmDuplicate,
    NotDuplicate,
    /// <summary>Escalation: grant 2 more attempts (once per case; from Implementing or Verifying only).</summary>
    GrantAttempts,
    /// <summary>Escalation: re-run investigation with guidance.</summary>
    RerunInvestigation,
    Replan,
    TakeOver,
    Close,
}
