using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace AutoDev.Contracts.Security;

/// <summary>
/// The per-run <c>sandboxd</c> token (spec Sections 3.1 and 5.3), bound to the sandbox, <c>agentRunId</c> and the
/// activity attempt. The agent runner (or verify runner) and the sandbox controller derive it from a shared key, so
/// the token never travels through Temporal history; the controller hands <c>sandboxd</c> only its hash.
/// </summary>
public static class SandboxRunTokens
{
    /// <summary>base64url(HMAC-SHA256(key, <c>sandboxd/v1|{sandboxId}|{agentRunId}|{attempt}</c>)).</summary>
    public static string Derive(ReadOnlySpan<byte> key, string sandboxId, string agentRunId, int attempt)
    {
        if (key.Length < 32) throw new ArgumentException("The run-token key must be at least 32 bytes", nameof(key));
        byte[] input = Encoding.UTF8.GetBytes($"sandboxd/v1|{sandboxId}|{agentRunId}|{attempt}");
        return Base64Url.EncodeToString(HMACSHA256.HashData(key, input));
    }

    /// <summary>Lowercase hex SHA-256 of a token: what <c>sandboxd</c> stores and compares.</summary>
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>Constant-time check of <paramref name="token"/> against a stored hash.</summary>
    public static bool Matches(string token, string expectedHash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(token)), Encoding.ASCII.GetBytes(expectedHash));
}
