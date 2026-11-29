using System.Security.Cryptography;
using System.Text;
using AutoDev.Activities.Integrations.Ingest;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts;
using AutoDev.Data;
using AutoDev.Data.Artifacts;
using AutoDev.Edge.Security.Inbox;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Tests.Ingest;

/// <summary>
/// Cross-group check (INTEGRATION-PLAN): the inbox <c>BlobRef</c> that the edge's raw payload store writes
/// (<c>autodev-artifacts-{tenant}/restricted/{env}/inbox/...</c>, through <c>BlobLocation.Path()</c>) is exactly what
/// <see cref="RawBodyReader"/> parses and verifies (spec Sections 3.1 and 9.4).
/// </summary>
public sealed class InboxBlobRefCrossCheckTests
{
    private readonly TestStores _stores = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheEdgeWrittenBlobRefReadsBackThroughRawBodyReader()
    {
        byte[] body = Encoding.UTF8.GetBytes("""{"event":{"type":"app_mention","text":"Overnight shifts end on the wrong day"}}""");
        string sha = Convert.ToHexStringLower(SHA256.HashData(body));
        var edge = new BlobRawPayloadStore(_stores.Blobs, Options.Create(new ArtifactStoreOptions()));

        string blobRef = await edge.PutAsync(TestStores.Tenant, "slack", body, sha, "application/json", _stores.Time.GetUtcNow(), Ct);
        var inbox = new InboxRef("slack:T0001:Ev01", "slack", blobRef, sha, _stores.Time.GetUtcNow());

        Assert.StartsWith($"autodev-artifacts-{TestStores.Tenant}/restricted/", blobRef, StringComparison.Ordinal);
        Assert.Contains("/inbox/slack/", blobRef, StringComparison.Ordinal);
        Assert.Equal(body, await new RawBodyReader(_stores.Blobs).ReadAsync(TestStores.Tenant, inbox, Ct));
        // Another tenant's reader refuses the same reference.
        Assert.Throws<FormatException>(() => RawBodyReader.Parse("other-tenant", blobRef));
    }
}
