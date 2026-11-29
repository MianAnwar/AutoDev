namespace AutoDev.Contracts.Audit;

/// <summary>The result of an append: the entry's position and hash.</summary>
/// <param name="AlreadyRecorded">True when the event key was already in the chain (an idempotent retry).</param>
public sealed record LedgerReceipt(long Seq, string Hash, bool AlreadyRecorded);
