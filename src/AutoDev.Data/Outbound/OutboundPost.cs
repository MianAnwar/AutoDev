using AutoDev.Contracts;
using AutoDev.Contracts.Activities;

namespace AutoDev.Data.Outbound;

/// <summary>
/// Metadata of one thing AutoDev posted (spec Section 6.4: the nightly <c>OutboundPhiSweepWorkflow</c> re-scans what
/// AutoDev posted). Where it lives and the hash of what was posted; never the text.
/// </summary>
/// <param name="EventKey">The side effect's idempotency key (Section 10.4); unique per tenant.</param>
/// <param name="Location">Where the post lives, built by code from IDs, for example <c>slack:T1/C1/1793715525.001200</c>,
/// <c>jira:TK-123/comment/10001</c> or <c>github:ssi/repo#42/comment/7</c>.</param>
/// <param name="ContentSha256">Lowercase hex SHA-256 of the exact text posted, so the sweep can tell an edited post.</param>
/// <param name="ContentRef">The clean artifact the text was rendered from, when there is one.</param>
public sealed record OutboundPost(
    string Tenant,
    string CaseId,
    string EventKey,
    OutboundTarget Target,
    string Location,
    string ContentSha256,
    DateTimeOffset PostedAt,
    ArtifactRef? ContentRef = null);

/// <summary>A stored <see cref="OutboundPost"/> and its sequence number, the paging cursor of a sweep.</summary>
public sealed record OutboundPostEntry(long Sequence, OutboundPost Post);
