namespace AutoDev.Data.KillSwitches;

/// <summary>
/// One person's pending assertion to lift a pause (spec Section 8.7): a <c>case.resume</c> actor token bound to the pause
/// command. <paramref name="ActorOid"/> and <paramref name="ExpiresAt"/> are read from the verified token by the caller.
/// </summary>
/// <param name="CommandId">The <c>PauseCommand.CommandId</c> being lifted (the token's subject).</param>
/// <param name="Token">The actor token (valid at most 5 minutes).</param>
public sealed record ResumeAssertion(string CommandId, string ActorOid, string Token, DateTimeOffset ExpiresAt, DateTimeOffset CreatedAt);
