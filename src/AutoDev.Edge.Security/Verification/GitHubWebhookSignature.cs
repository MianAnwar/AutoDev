using System.Security.Cryptography;
using System.Text;

namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// GitHub webhook signatures (spec Sections 3.2, 8.5 and 9.1): <c>X-Hub-Signature-256: sha256=hex(HMAC-SHA256(secret, raw
/// body))</c>, compared in constant time. The HMAC carries no timestamp, so replays are stopped by the
/// <c>X-GitHub-Delivery</c> inbox key (kept at least 45 days), not here.
/// </summary>
public static class GitHubWebhookSignature
{
    public const string SignatureHeader = "X-Hub-Signature-256";
    public const string DeliveryHeader = "X-GitHub-Delivery";
    public const string EventHeader = "X-GitHub-Event";

    private const string Prefix = "sha256=";

    /// <summary>The <c>X-Hub-Signature-256</c> value for <paramref name="body"/>.</summary>
    public static string Compute(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> body) =>
        Prefix + Convert.ToHexStringLower(HMACSHA256.HashData(secret, body));

    /// <summary>Checks <paramref name="signature"/> against <paramref name="body"/>.</summary>
    public static SignatureCheck Verify(ReadOnlySpan<byte> secret, string? signature, ReadOnlySpan<byte> body)
    {
        if (secret.IsEmpty) throw new InvalidOperationException("No GitHub webhook secret is configured");
        if (string.IsNullOrEmpty(signature)) return SignatureCheck.Missing;
        if (!signature.StartsWith(Prefix, StringComparison.Ordinal) || signature.Length != Prefix.Length + 64) return SignatureCheck.Malformed;
        byte[] expected = Encoding.ASCII.GetBytes(Compute(secret, body));
        byte[] actual = Encoding.ASCII.GetBytes(signature.ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, actual) ? SignatureCheck.Valid : SignatureCheck.BadSignature;
    }
}
