using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Audit;

/// <summary>
/// One decision or side effect to append to the ledger (spec Section 8.8). Human text is never recorded: only refs and
/// hashes. <see cref="EventKey"/> is unique per tenant, so a retried append returns the existing entry.
/// </summary>
/// <param name="ActorId">Entra object ID for humans, <c>{agent}@{version}</c> for agents, the service name for system.</param>
/// <param name="Action">A stable verb such as <c>case.transition</c>, <c>gate.decided</c>, <c>github.pr.opened</c>.</param>
/// <param name="ObjectRef">What the event is about: an artifact ID, workflow ID, PR or ticket key.</param>
public sealed record LedgerEventInput(
    string Tenant,
    string? CaseId,
    string EventKey,
    ActorKind ActorType,
    string ActorId,
    string Action,
    string? ObjectRef,
    string? PayloadSha256,
    string? PolicyVersion,
    string? PolicyDecisionId,
    string? TraceId,
    DateTimeOffset At,
    LedgerEventClass Class = LedgerEventClass.Case);
