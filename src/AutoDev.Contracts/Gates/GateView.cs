using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Gates;

/// <summary>The <c>GetGate</c> query result (metadata only).</summary>
/// <param name="RequiresStepUp">From <see cref="GateSpec.RequiresStepUp"/>: the portal asks for step-up and a written
/// reason from this, never from the case tier (review finding SEC-7).</param>
/// <param name="RequiredAuthContext">From <see cref="GateSpec.RequiredAuthContext"/>: the context the step-up must satisfy.</param>
/// <param name="OverlapAcknowledgementRequired">From the spec: an Approve must acknowledge the overlap banner.</param>
/// <param name="QuarantineAcknowledgementRequired">From the spec: an Approve must acknowledge the quarantined text.</param>
/// <param name="Budget">For BudgetExtension gates: what the form shows and the cap an Approve must exceed.</param>
public sealed record GateView(
    string GateId,
    GateKind Kind,
    GateStatus Status,
    string Nonce,
    int PlanVersion,
    string PlanSha256,
    DateTimeOffset OpenedAt,
    int DecisionCount,
    IReadOnlyList<CardCopy> Cards,
    bool RequiresStepUp = false,
    string? RequiredAuthContext = null,
    bool OverlapAcknowledgementRequired = false,
    bool QuarantineAcknowledgementRequired = false,
    BudgetRequestInfo? Budget = null);
