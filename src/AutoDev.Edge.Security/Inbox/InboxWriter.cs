using System.Security.Cryptography;
using AutoDev.Contracts;
using AutoDev.Contracts.Security;
using AutoDev.Data.Inbox;

namespace AutoDev.Edge.Security.Inbox;

/// <summary>One verified inbound request to persist.</summary>
/// <param name="Key">The Section 10.4 idempotency key, for example <c>slack:{team_id}:{event_id}</c>.</param>
/// <param name="Source"><c>slack</c>, <c>teams</c>, <c>github</c> or <c>portal</c>.</param>
/// <param name="ActorToken">A gate click's minted actor token: stored in the row's own short-lived column, never in the routing.</param>
public sealed record InboxSubmission(string Tenant, string Key, string Source, ReadOnlyMemory<byte> Body, string ContentType, InboxRouting Routing,
    bool Synthetic = false, InboxActorToken? ActorToken = null);

/// <summary>Whether a submission created a row.</summary>
public enum InboxWriteStatus
{
    Inserted,
    /// <summary>The key already exists (a Slack retry, a GitHub redelivery, a double click): acknowledge and do nothing.</summary>
    Duplicate,
}

/// <summary>The outcome of <see cref="InboxWriter.WriteAsync"/>; <see cref="Ref"/> is set when inserted.</summary>
public sealed record InboxWrite(InboxWriteStatus Status, InboxRef? Ref);

/// <summary>
/// Persists a verified request (spec Sections 3.1, 3.3 and 9.4): the raw body to <c>restricted</c>, then a metadata-only
/// inbox row whose expiry is the key family's dedupe window (25 h chat, 45 days GitHub). Idempotent by key. A minted actor
/// token goes to the row's <c>actor_token</c> column with an expiry of at most <see cref="VerifiedActorToken.MaxLifetime"/>,
/// so the dispatcher's purge removes it within minutes even when the row is never dispatched.
/// </summary>
public sealed class InboxWriter(IInboxStore inbox, IRawPayloadStore raw, TimeProvider time)
{
    /// <summary>True when a row with <paramref name="key"/> exists (checked before any blob write or signer call).</summary>
    public async Task<bool> ExistsAsync(string key, CancellationToken cancellationToken = default) =>
        await inbox.GetAsync(key, cancellationToken).ConfigureAwait(false) is not null;

    /// <summary>Stores the body and inserts the row.</summary>
    public async Task<InboxWrite> WriteAsync(InboxSubmission submission, CancellationToken cancellationToken = default)
    {
        if (await ExistsAsync(submission.Key, cancellationToken).ConfigureAwait(false)) return new InboxWrite(InboxWriteStatus.Duplicate, null);
        DateTimeOffset now = time.GetUtcNow();
        string sha256 = Convert.ToHexStringLower(SHA256.HashData(submission.Body.Span));
        string blobRef = await raw.PutAsync(submission.Tenant, submission.Source, submission.Body, sha256, submission.ContentType, now, cancellationToken)
            .ConfigureAwait(false);
        var row = new InboxRow(submission.Key, submission.Source, blobRef, sha256, now, submission.Routing.ToJson(),
            now + IdempotencyKeys.RetentionFor(submission.Key), submission.Synthetic, Capped(submission.ActorToken, now));
        bool inserted = await inbox.TryInsertAsync(row, cancellationToken).ConfigureAwait(false);
        return inserted ? new InboxWrite(InboxWriteStatus.Inserted, row.ToRef()) : new InboxWrite(InboxWriteStatus.Duplicate, null);
    }

    private static InboxActorToken? Capped(InboxActorToken? token, DateTimeOffset now)
    {
        DateTimeOffset latest = now + VerifiedActorToken.MaxLifetime;
        return token is not null && token.ExpiresAt > latest ? token with { ExpiresAt = latest } : token;
    }
}
