using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Audit;
using AutoDev.Data.Outbound;

namespace AutoDev.Activities.Integrations.Ops;

/// <summary>
/// Records what AutoDev posted where (spec Section 6.4) after each successful chat post and Jira write, for the nightly
/// <c>SweepOutboundPhi</c>: the location built from IDs, the SHA-256 of the exact text and the clean artifact it was
/// rendered from. Never the text itself.
/// </summary>
public sealed class OutboundPosts(IOutboundPostStore store, TimeProvider time)
{
    /// <summary>Records one post; a retried side effect with the same <paramref name="eventKey"/> is recorded once.</summary>
    public Task<bool> RecordAsync(string tenant, string caseId, string eventKey, OutboundTarget target, string location, string postedText,
        ArtifactRef? contentRef, CancellationToken cancellationToken) =>
        store.RecordAsync(new OutboundPost(tenant, caseId, eventKey, target, location, LedgerHasher.Sha256Hex(postedText), time.GetUtcNow(), contentRef),
            cancellationToken);
}
