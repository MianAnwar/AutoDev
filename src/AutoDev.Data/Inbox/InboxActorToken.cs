namespace AutoDev.Data.Inbox;

/// <summary>
/// The <c>VerifiedActor</c> token the approval signer minted for a gate click (spec Section 4.6: valid at most 5 minutes).
/// It is stored in its own column, cleared when the row is dispatched and purged at <paramref name="ExpiresAt"/>, so it
/// never sits in the routing JSON for the row's 25-hour dedupe window.
/// </summary>
/// <param name="ExpiresAt">The token's <c>exp</c>.</param>
public sealed record InboxActorToken(string Token, DateTimeOffset ExpiresAt);
