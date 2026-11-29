namespace AutoDev.Data.Ledger;

/// <summary>The head of a tenant chain: its last seq and hash (seq 0 and the genesis hash when empty).</summary>
public sealed record LedgerHead(string Tenant, long Seq, string Hash);
