namespace AutoDev.Data.Idempotency;

/// <summary>
/// Idempotency keys per side effect (spec Section 10.4): for example the LLM step key
/// <c>{caseId}:{phase}:a{attempt}:{step}:{inputSha256}</c> maps to the stored artifact ref, and <c>(caseId, cardType)</c>
/// maps to the posted chat message. The first writer wins; later writers read its value.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>The stored JSON value of <paramref name="key"/>, or null.</summary>
    Task<string?> TryGetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Stores <paramref name="valueJson"/> unless the key exists; returns whichever value is stored.</summary>
    Task<IdempotencyClaim> PutIfAbsentAsync(string key, string scope, string valueJson, DateTimeOffset now, DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes expired keys; returns the count.</summary>
    Task<int> PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken = default);
}
