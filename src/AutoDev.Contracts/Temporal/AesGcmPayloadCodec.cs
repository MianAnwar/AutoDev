using System.Security.Cryptography;
using Google.Protobuf;
using Temporalio.Api.Common.V1;
using Temporalio.Converters;

namespace AutoDev.Contracts.Temporal;

/// <summary>
/// AES-256-GCM payload codec (spec Sections 3.1 and 11.5): Temporal payloads are encrypted, and only the codec server
/// decrypts them for authorized operators. Each payload carries the key ID, so keys rotate without re-encrypting history.
/// </summary>
public sealed class AesGcmPayloadCodec : IPayloadCodec
{
    private const string Encoding = "binary/encrypted";
    private const string KeyIdMetadata = "encryption-key-id";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly PayloadKeyRing _keys;

    /// <summary>Creates a codec over <paramref name="keys"/>; the current key encrypts, any known key decrypts.</summary>
    public AesGcmPayloadCodec(PayloadKeyRing keys) => _keys = keys;

    /// <inheritdoc />
    public Task<IReadOnlyCollection<Payload>> EncodeAsync(IReadOnlyCollection<Payload> payloads) =>
        Task.FromResult<IReadOnlyCollection<Payload>>(payloads.Select(Encode).ToList());

    /// <inheritdoc />
    public Task<IReadOnlyCollection<Payload>> DecodeAsync(IReadOnlyCollection<Payload> payloads) =>
        Task.FromResult<IReadOnlyCollection<Payload>>(payloads.Select(Decode).ToList());

    private Payload Encode(Payload payload)
    {
        byte[] plaintext = payload.ToByteArray();
        byte[] output = new byte[NonceSize + plaintext.Length + TagSize];
        Span<byte> nonce = output.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using (var aes = new AesGcm(_keys.CurrentKey.Span, TagSize))
        {
            aes.Encrypt(nonce, plaintext, output.AsSpan(NonceSize, plaintext.Length), output.AsSpan(NonceSize + plaintext.Length, TagSize));
        }
        var encoded = new Payload { Data = ByteString.CopyFrom(output) };
        encoded.Metadata["encoding"] = ByteString.CopyFromUtf8(Encoding);
        encoded.Metadata[KeyIdMetadata] = ByteString.CopyFromUtf8(_keys.CurrentKeyId);
        return encoded;
    }

    private Payload Decode(Payload payload)
    {
        if (!payload.Metadata.TryGetValue("encoding", out ByteString? encoding) || encoding.ToStringUtf8() != Encoding) return payload;
        string keyId = payload.Metadata.TryGetValue(KeyIdMetadata, out ByteString? id) ? id.ToStringUtf8() : "";
        ReadOnlyMemory<byte> key = _keys.Find(keyId) ?? throw new CryptographicException($"Unknown payload key {keyId}");
        ReadOnlySpan<byte> data = payload.Data.Span;
        if (data.Length < NonceSize + TagSize) throw new CryptographicException("Encrypted payload is truncated");
        byte[] plaintext = new byte[data.Length - NonceSize - TagSize];
        using (var aes = new AesGcm(key.Span, TagSize))
        {
            aes.Decrypt(data[..NonceSize], data.Slice(NonceSize, plaintext.Length), data[^TagSize..], plaintext);
        }
        return Payload.Parser.ParseFrom(plaintext);
    }
}
