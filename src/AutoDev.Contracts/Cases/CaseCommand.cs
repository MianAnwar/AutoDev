namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>Cancel</c> and <c>TakeOver</c> Update argument: a <c>VerifiedActor</c> token (requester, case owner or an
/// eligible approver) and an optional reason as an inbox ref.
/// </summary>
public sealed record CaseCommand(string ActorToken, InboxRef? ReasonRef = null);
