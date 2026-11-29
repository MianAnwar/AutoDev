using System.Text.Json;
using AutoDev.Contracts.Artifacts;

namespace AutoDev.Data.Idempotency;

/// <summary>Typed helpers over <see cref="IIdempotencyStore"/> (camelCase JSON).</summary>
public static class IdempotencyStoreExtensions
{
    /// <summary>The stored value of <paramref name="key"/>, deserialized.</summary>
    public static async Task<T?> TryGetAsync<T>(this IIdempotencyStore store, string key, CancellationToken cancellationToken = default) where T : class =>
        await store.TryGetAsync(key, cancellationToken) is { } json ? JsonSerializer.Deserialize<T>(json, ArtifactJson.Options) : null;

    /// <summary>Stores <paramref name="value"/> unless the key exists; returns the stored value.</summary>
    public static async Task<T> PutIfAbsentAsync<T>(this IIdempotencyStore store, string key, string scope, T value, DateTimeOffset now,
        DateTimeOffset expiresAt, CancellationToken cancellationToken = default) where T : class
    {
        IdempotencyClaim claim = await store.PutIfAbsentAsync(key, scope, JsonSerializer.Serialize(value, ArtifactJson.Options), now, expiresAt, cancellationToken);
        return JsonSerializer.Deserialize<T>(claim.ValueJson, ArtifactJson.Options)!;
    }
}
