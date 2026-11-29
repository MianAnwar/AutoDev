using System.Text;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Edge.Tests.Signatures;

/// <summary><c>X-Hub-Signature-256</c> (spec Section 8.5), with the example from GitHub's webhook documentation.</summary>
public sealed class GitHubSignatureTests
{
    // GitHub's documented example ("Validating webhook deliveries"): a public test vector, not a real secret.
    private static readonly byte[] Secret = Encoding.UTF8.GetBytes("It's a Secret to Everybody");
    private static readonly byte[] Payload = Encoding.UTF8.GetBytes("Hello, World!");
    private const string Expected = "sha256=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17";

    [Fact]
    public void Computes_the_documented_signature() => Assert.Equal(Expected, GitHubWebhookSignature.Compute(Secret, Payload));

    [Fact]
    public void Accepts_the_documented_delivery() => Assert.Equal(SignatureCheck.Valid, GitHubWebhookSignature.Verify(Secret, Expected, Payload));

    [Fact]
    public void Rejects_a_tampered_payload() =>
        Assert.Equal(SignatureCheck.BadSignature, GitHubWebhookSignature.Verify(Secret, Expected, Encoding.UTF8.GetBytes("Hello, World?")));

    [Fact]
    public void Rejects_a_wrong_secret() =>
        Assert.Equal(SignatureCheck.BadSignature, GitHubWebhookSignature.Verify(Encoding.UTF8.GetBytes("other"), Expected, Payload));

    [Theory]
    [InlineData(null, SignatureCheck.Missing)]
    [InlineData("", SignatureCheck.Missing)]
    [InlineData("sha1=757107ea0eb2509fc211221cce984b8a37570b6d7586c22c46f4379c8b043e17", SignatureCheck.Malformed)]
    [InlineData("sha256=abc", SignatureCheck.Malformed)]
    public void Rejects_missing_or_malformed_headers(string? header, SignatureCheck expected) =>
        Assert.Equal(expected, GitHubWebhookSignature.Verify(Secret, header, Payload));
}
