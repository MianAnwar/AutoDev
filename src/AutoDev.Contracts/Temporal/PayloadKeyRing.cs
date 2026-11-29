namespace AutoDev.Contracts.Temporal;

/// <summary>
/// The AES-256 keys of the payload codec, by key ID. Hosts load them from Key Vault (no keys in configuration files);
/// tests generate them.
/// </summary>
public sealed class PayloadKeyRing
{
    private readonly Dictionary<string, ReadOnlyMemory<byte>> _keys;

    /// <summary>Creates a ring whose <paramref name="currentKeyId"/> encrypts new payloads.</summary>
    public PayloadKeyRing(string currentKeyId, IReadOnlyDictionary<string, byte[]> keys)
    {
        if (!keys.ContainsKey(currentKeyId)) throw new ArgumentException("The current key is not in the ring", nameof(currentKeyId));
        foreach ((string id, byte[] key) in keys)
        {
            if (key.Length != 32) throw new ArgumentException($"Key {id} is not 256 bits", nameof(keys));
        }
        _keys = keys.ToDictionary(k => k.Key, k => (ReadOnlyMemory<byte>)k.Value.ToArray(), StringComparer.Ordinal);
        CurrentKeyId = currentKeyId;
    }

    /// <summary>The key ID used to encrypt.</summary>
    public string CurrentKeyId { get; }

    /// <summary>The key used to encrypt.</summary>
    public ReadOnlyMemory<byte> CurrentKey => _keys[CurrentKeyId];

    /// <summary>The key with <paramref name="keyId"/>, or null.</summary>
    public ReadOnlyMemory<byte>? Find(string keyId) => _keys.TryGetValue(keyId, out ReadOnlyMemory<byte> key) ? key : null;
}
