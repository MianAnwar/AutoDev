namespace AutoDev.Contracts.Audit;

/// <summary>The result of recomputing a chain (spec Sections 7.6 and 8.8: any failure pages).</summary>
/// <param name="FirstInvalidSeq">The first entry whose link or hash does not verify.</param>
/// <param name="Reason">A stable code: <c>prev_hash_mismatch</c>, <c>hash_mismatch</c>, <c>seq_gap</c>, <c>tenant_mismatch</c>.</param>
public sealed record LedgerVerification(bool Valid, long Count, long? FirstInvalidSeq, string? Reason, string HeadHash);
