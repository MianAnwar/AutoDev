using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Gates;

/// <summary>
/// The <c>SubmitDecision</c> Update argument (spec Sections 4.6 and 8.5). The card carries
/// <c>{gateId, planVersion, planSha256, nonce}</c>; the dispatcher adds the <c>VerifiedActor</c> token minted by the
/// approval signer. Update ID = <c>{gateId}:{actorOid}:{nonce}</c>.
/// </summary>
/// <param name="Option">The chosen plan option (A, B or C) for PlanApproval.</param>
/// <param name="CommentRef">A comment or written reason as an inbox ref (passes <c>IngestHumanText</c>).</param>
/// <param name="Card">The clicked card copy; must be one recorded in <c>gate.cards[]</c>.</param>
/// <param name="NewCapUsd">For BudgetExtension approvals.</param>
public sealed record GateDecisionRequest(
    string GateId,
    int PlanVersion,
    string PlanSha256,
    string Nonce,
    string ActorToken,
    DecisionKind Decision,
    string? Option = null,
    InboxRef? CommentRef = null,
    CardCopy? Card = null,
    bool OverlapAcknowledged = false,
    bool QuarantineAcknowledged = false,
    decimal? NewCapUsd = null);
