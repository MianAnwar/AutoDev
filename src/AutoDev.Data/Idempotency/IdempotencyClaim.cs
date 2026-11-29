namespace AutoDev.Data.Idempotency;

/// <summary>The stored value for a key, and whether this call stored it.</summary>
public sealed record IdempotencyClaim(bool Inserted, string ValueJson);
