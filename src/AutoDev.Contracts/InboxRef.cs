namespace AutoDev.Contracts;

/// <summary>
/// A metadata-only reference to an inbox row (spec Sections 3.1 and 9.4). The raw body lives only in the
/// <c>restricted</c> container; workflows never see text.
/// </summary>
/// <param name="InboxId">The idempotency key, for example <c>slack:{team_id}:{event_id}</c>.</param>
/// <param name="Source"><c>slack</c>, <c>teams</c>, <c>github</c> or <c>portal</c>.</param>
/// <param name="BlobRef">Location of the raw body in <c>restricted</c>.</param>
/// <param name="BodySha256">SHA-256 of the raw body.</param>
public sealed record InboxRef(string InboxId, string Source, string BlobRef, string BodySha256, DateTimeOffset ReceivedAt);
