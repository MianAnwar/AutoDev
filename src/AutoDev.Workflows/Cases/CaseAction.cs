using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// One side effect emitted by the pure transition function and performed by <c>CaseWorkflow</c> (spec Section 4.4).
/// Notification writes are best-effort: exhausting their retries sets <c>NotificationDebt</c> and never parks.
/// </summary>
/// <param name="EventKey">Idempotency key within the case, for example <c>pr-opened</c> or <c>parked:3</c>.</param>
public sealed record CaseAction(CaseActionKind Kind, string EventKey)
{
    public ThreadMessageKind? Message { get; init; }
    public string? ReasonCode { get; init; }
    public IReadOnlyList<ArtifactRef> Refs { get; init; } = [];
    public string? CardType { get; init; }
    public ChannelRef? Channel { get; init; }
    public JiraTarget? JiraTarget { get; init; }
    public JiraCommentKind? JiraComment { get; init; }
    public string? AssigneeOid { get; init; }
    public PrivateNoticeKind? Notice { get; init; }
    public PrivacyTicketKind? Ticket { get; init; }
    public GuardrailEventType? Guardrail { get; init; }
    public OpsNoticeKind? OpsNotice { get; init; }
    public decimal NewCapUsd { get; init; }
    public BudgetAdjustmentReason? BudgetReason { get; init; }
    public string? GateId { get; init; }
    public IReadOnlyList<string> ArtifactIds { get; init; } = [];
    public long? RunId { get; init; }

    /// <summary>A templated thread post.</summary>
    public static CaseAction Thread(ThreadMessageKind kind, string eventKey, string? reasonCode = null, IReadOnlyList<ArtifactRef>? refs = null) =>
        new(CaseActionKind.ThreadMessage, eventKey) { Message = kind, ReasonCode = reasonCode, Refs = refs ?? [] };

    /// <summary>Edit the case card.</summary>
    public static CaseAction Card(string eventKey) => new(CaseActionKind.UpdateCard, eventKey);
}
