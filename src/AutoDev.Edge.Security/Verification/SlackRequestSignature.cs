using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AutoDev.Edge.Security.Verification;

/// <summary>
/// Slack request signing v0 (spec Sections 3.2 and 8.5): <c>v0=hex(HMAC-SHA256(signing secret, "v0:{timestamp}:{raw body}"))</c>
/// over the exact raw body, compared in constant time, with a 5-minute window on <c>X-Slack-Request-Timestamp</c>.
/// <c>autodev-ingress</c> runs it before persisting, and <c>autodev-approval-signer</c> runs it again on every click: the
/// signer never trusts the caller's verification.
/// </summary>
public static class SlackRequestSignature
{
    public const string SignatureHeader = "X-Slack-Signature";
    public const string TimestampHeader = "X-Slack-Request-Timestamp";

    /// <summary>Set by Slack on redeliveries; the inbox key makes them idempotent.</summary>
    public const string RetryNumHeader = "X-Slack-Retry-Num";

    /// <summary>The replay window around the request timestamp.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private const string Prefix = "v0=";

    /// <summary>The <c>X-Slack-Signature</c> value for <paramref name="body"/> sent at <paramref name="timestamp"/>.</summary>
    public static string Compute(ReadOnlySpan<byte> signingSecret, string timestamp, ReadOnlySpan<byte> body)
    {
        byte[] prefix = Encoding.ASCII.GetBytes($"v0:{timestamp}:");
        byte[] baseString = new byte[prefix.Length + body.Length];
        prefix.CopyTo(baseString, 0);
        body.CopyTo(baseString.AsSpan(prefix.Length));
        return Prefix + Convert.ToHexStringLower(HMACSHA256.HashData(signingSecret, baseString));
    }

    /// <summary>Checks the headers against <paramref name="body"/> at <paramref name="now"/>.</summary>
    public static SignatureCheck Verify(ReadOnlySpan<byte> signingSecret, string? timestamp, string? signature, ReadOnlySpan<byte> body, DateTimeOffset now)
    {
        if (signingSecret.IsEmpty) throw new InvalidOperationException("No Slack signing secret is configured");
        if (string.IsNullOrEmpty(timestamp) || string.IsNullOrEmpty(signature)) return SignatureCheck.Missing;
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds()) return SignatureCheck.Malformed;
        if (!signature.StartsWith(Prefix, StringComparison.Ordinal) || signature.Length != Prefix.Length + 64) return SignatureCheck.Malformed;
        if ((now - DateTimeOffset.FromUnixTimeSeconds(seconds)).Duration() > Window) return SignatureCheck.Stale;

        byte[] expected = Encoding.ASCII.GetBytes(Compute(signingSecret, timestamp, body));
        byte[] actual = Encoding.ASCII.GetBytes(signature.ToLowerInvariant());
        return CryptographicOperations.FixedTimeEquals(expected, actual) ? SignatureCheck.Valid : SignatureCheck.BadSignature;
    }
}
