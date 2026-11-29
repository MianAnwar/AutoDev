using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Security;

/// <summary>
/// JWS compact serialization with ES256: <c>base64url(header).base64url(payload).base64url(r||s)</c>. The signature
/// covers the exact transmitted bytes, so no JSON canonicalization is needed.
/// </summary>
internal static class CompactJws
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static async Task<string> SignAsync<TPayload>(string type, TPayload payload, ITokenSigner signer, CancellationToken ct)
    {
        string header = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(new Header("ES256", type, signer.KeyId), Json));
        string body = Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(payload, Json));
        string signingInput = header + "." + body;
        byte[] signature = await signer.SignAsync(Encoding.ASCII.GetBytes(signingInput), ct).ConfigureAwait(false);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }

    /// <summary>Parses without verifying. Returns null when the token is not well formed.</summary>
    public static Parsed<TPayload>? Read<TPayload>(string? token) where TPayload : class
    {
        if (string.IsNullOrEmpty(token)) return null;
        string[] parts = token.Split('.');
        if (parts.Length != 3) return null;
        try
        {
            Header? header = JsonSerializer.Deserialize<Header>(Base64Url.DecodeFromChars(parts[0]), Json);
            TPayload? payload = JsonSerializer.Deserialize<TPayload>(Base64Url.DecodeFromChars(parts[1]), Json);
            byte[] signature = Base64Url.DecodeFromChars(parts[2]);
            if (header is null || payload is null) return null;
            return new Parsed<TPayload>(header, payload, Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), signature);
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Checks algorithm, type, key purpose and window, and the signature.</summary>
    public static TokenRejection VerifySignature<TPayload>(Parsed<TPayload> parsed, string expectedType, KeyPurpose purpose,
        TrustedKeys keys, DateTimeOffset now) where TPayload : class
    {
        if (parsed.Header.Alg != "ES256") return TokenRejection.UnsupportedAlgorithm;
        if (parsed.Header.Typ != expectedType) return TokenRejection.WrongType;
        TrustedKey? key = parsed.Header.Kid is null ? null : keys.FindById(parsed.Header.Kid);
        if (key is null) return TokenRejection.UnknownKey;
        if (key.Purpose != purpose) return TokenRejection.WrongPurpose;
        if (!key.IsValidAt(now)) return TokenRejection.KeyNotValidAtTime;
        return Es256.Verify(key, parsed.SigningInput, parsed.Signature) ? TokenRejection.None : TokenRejection.BadSignature;
    }

    internal sealed record Header(
        [property: JsonPropertyName("alg")] string Alg,
        [property: JsonPropertyName("typ")] string Typ,
        [property: JsonPropertyName("kid")] string? Kid);

    internal sealed record Parsed<TPayload>(Header Header, TPayload Payload, byte[] SigningInput, byte[] Signature);
}
