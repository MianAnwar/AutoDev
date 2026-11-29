using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoDev.GitHubApps.Text;

namespace AutoDev.GitHubApps.Tests;

/// <summary>The App JWT (spec Section 8.6: RS256, iss = client ID, iat = now - 60 s, exp = now + 9 min) and comment neutralization.</summary>
public sealed class GitHubAuthTests
{
    [Fact]
    public async Task AppJwtHasTheSpecClaimsAndVerifies()
    {
        using RSA rsa = RSA.Create(2048);
        using var signer = new PemGitHubAppJwtSigner(rsa.ExportPkcs8PrivateKeyPem());
        var now = new DateTimeOffset(2026, 11, 3, 15, 0, 0, TimeSpan.Zero);
        string jwt = await GitHubAppJwt.CreateAsync(signer, "Iv1.writer", now, TestContext.Current.CancellationToken);

        string[] parts = jwt.Split('.');
        using JsonDocument header = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[0]));
        using JsonDocument payload = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        Assert.Equal("RS256", header.RootElement.GetProperty("alg").GetString());
        Assert.Equal("Iv1.writer", payload.RootElement.GetProperty("iss").GetString());
        Assert.Equal(now.AddSeconds(-60).ToUnixTimeSeconds(), payload.RootElement.GetProperty("iat").GetInt64());
        Assert.Equal(now.AddMinutes(9).ToUnixTimeSeconds(), payload.RootElement.GetProperty("exp").GetInt64());
        Assert.True(rsa.VerifyData(Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}"), Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Theory]
    [InlineData("thanks @octocat", "thanks `@octocat`")]
    [InlineData("already `@octocat` quoted", "already `@octocat` quoted")]
    [InlineData("Resolves GH-12", "refs `GH-12`")]
    [InlineData("see #34 later", "see `#34` later")]
    [InlineData("<img src=x onerror=alert(1)>", "&lt;img src=x onerror=alert(1)&gt;")]
    [InlineData("email me: me@example.test", "email me: me@example.test")]
    public void CommentTextIsNeutralized(string input, string expected) => Assert.Equal(expected, GitHubTextSanitizer.Neutralize(input));
}
