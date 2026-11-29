using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace AutoDev.GitHubApps;

/// <summary>
/// The GitHub App JWT (spec Section 8.6): RS256, <c>iss</c> = client ID, <c>iat</c> = now minus 60 s, <c>exp</c> = now plus
/// 9 min. The signature comes from <see cref="IGitHubAppJwtSigner"/>, so the key never leaves Key Vault.
/// </summary>
public static class GitHubAppJwt
{
    /// <summary>Backdating that tolerates clock drift between AutoDev and GitHub.</summary>
    public static readonly TimeSpan IssuedAtSkew = TimeSpan.FromSeconds(60);

    /// <summary>Lifetime from now; GitHub rejects JWTs that live longer than 10 minutes.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(9);

    /// <summary>The unsigned <c>header.payload</c> part.</summary>
    public static string SigningInput(string clientId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        string header = Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        string payload = Encode(JsonSerializer.SerializeToUtf8Bytes(new
        {
            iat = (now - IssuedAtSkew).ToUnixTimeSeconds(),
            exp = (now + Lifetime).ToUnixTimeSeconds(),
            iss = clientId,
        }));
        return $"{header}.{payload}";
    }

    /// <summary>Creates and signs a JWT for <paramref name="clientId"/> at <paramref name="now"/>.</summary>
    public static async Task<string> CreateAsync(IGitHubAppJwtSigner signer, string clientId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        string input = SigningInput(clientId, now);
        byte[] signature = await signer.SignRs256Async(Encoding.ASCII.GetBytes(input), cancellationToken).ConfigureAwait(false);
        return $"{input}.{Encode(signature)}";
    }

    private static string Encode(byte[] bytes) => Base64Url.EncodeToString(bytes);
}
