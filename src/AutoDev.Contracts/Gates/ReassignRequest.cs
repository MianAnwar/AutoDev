namespace AutoDev.Contracts.Gates;

/// <summary>
/// The <c>Reassign</c> Update (spec Sections 4.6 and 8.4): the EM or case owner adds named CODEOWNERS when no eligible
/// approver is available. It issues a new nonce and writes a ledger event.
/// </summary>
public sealed record ReassignRequest(string ActorToken, IReadOnlyList<EligibleApprover> AddedCodeowners);
