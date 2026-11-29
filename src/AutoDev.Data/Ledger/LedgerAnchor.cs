namespace AutoDev.Data.Ledger;

/// <summary>An hourly anchor of a chain head to WORM storage (spec Section 8.8).</summary>
public sealed record LedgerAnchor(string Tenant, long Seq, string Hash, long Count, DateTimeOffset AnchoredAt, string BlobName);
