namespace AutoDev.Contracts.Gates;

/// <summary>The <c>Withdraw</c> Update (requester or case owner, with a <c>VerifiedActor</c> token).</summary>
public sealed record GateCommand(string ActorToken, InboxRef? ReasonRef = null);
