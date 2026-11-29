using System.Text.Json;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Ledger;

namespace AutoDev.Data.Artifacts;

/// <summary>
/// Anchors a tenant chain head to WORM storage (spec Section 8.8: hourly, <c>{yyyy}/{mm}/{dd}/{hh}.anchor.json</c> in the
/// tenant's <c>ledger-anchors</c> container) and records the anchor in PostgreSQL.
/// </summary>
public sealed class LedgerAnchorService(ILedgerStore ledger, IBlobBackend blobs)
{
    /// <summary>Anchors the current head for <paramref name="hour"/>; returns null when the chain is empty, unchanged since the last anchor, or this hour is already anchored.</summary>
    public async Task<LedgerAnchor?> AnchorAsync(string tenant, DateTimeOffset hour, CancellationToken cancellationToken = default)
    {
        LedgerHead head = await ledger.GetHeadAsync(tenant, cancellationToken);
        if (head.Seq == 0) return null;
        if (await ledger.GetLastAnchorAsync(tenant, cancellationToken) is { } last && last.Seq == head.Seq) return null;

        var location = new BlobLocation(tenant, ArtifactPaths.LedgerAnchorContainer, ArtifactPaths.LedgerAnchor(hour));
        var anchor = new LedgerAnchor(tenant, head.Seq, head.Hash, head.Seq, hour, location.Name);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(anchor, ArtifactJson.Options);
        var metadata = new Dictionary<string, string> { ["seq"] = head.Seq.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (!await blobs.TryCreateAsync(location, body, "application/json", metadata, cancellationToken)) return null;   // this hour is anchored
        await blobs.LockAsync(location, hour + RetentionClass.Governance.Period(), cancellationToken);
        await ledger.RecordAnchorAsync(anchor, cancellationToken);
        return anchor;
    }
}
