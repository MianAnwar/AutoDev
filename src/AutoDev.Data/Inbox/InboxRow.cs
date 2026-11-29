namespace AutoDev.Data.Inbox;

/// <summary>
/// A metadata-only inbox row (spec Sections 2.3 row 2 and 9.4): <c>{key, source, blobRef, bodySha256, receivedAt,
/// routing metadata}</c>. No message body is ever stored here.
/// </summary>
/// <param name="RoutingJson">Routing metadata as JSON (<see cref="InboxRouting"/>: team, channel, thread, sender IDs); never text.</param>
/// <param name="ExpiresAt">Dedupe window end: 25 h for chat keys, 45 days for GitHub deliveries.</param>
/// <param name="ActorToken">A gate click's minted actor token; null once dispatched or expired.</param>
public sealed record InboxRow(
    string Key,
    string Source,
    string BlobRef,
    string BodySha256,
    DateTimeOffset ReceivedAt,
    string RoutingJson,
    DateTimeOffset ExpiresAt,
    bool Synthetic = false,
    InboxActorToken? ActorToken = null)
{
    /// <summary>The inbox ref handed to workflows.</summary>
    public Contracts.InboxRef ToRef() => new(Key, Source, BlobRef, BodySha256, ReceivedAt);
}
