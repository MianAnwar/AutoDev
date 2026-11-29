using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>
/// The trusted public keys snapshotted into a gate or a case (spec Section 4.6). Verification is pure: keys come in
/// as data through an activity, never from configuration read inside a workflow.
/// </summary>
public sealed record TrustedKeys(IReadOnlyList<TrustedKey> Keys)
{
    /// <summary>No keys: every verification fails closed.</summary>
    public static TrustedKeys Empty { get; } = new(Array.Empty<TrustedKey>());

    /// <summary>The key with <paramref name="keyId"/>, whatever its purpose.</summary>
    public TrustedKey? FindById(string keyId) => Keys.FirstOrDefault(k => string.Equals(k.KeyId, keyId, StringComparison.Ordinal));

    /// <summary>Only the keys allowed for <paramref name="purpose"/>.</summary>
    public TrustedKeys ForPurpose(KeyPurpose purpose) => new(Keys.Where(k => k.Purpose == purpose).ToList());
}
