using System.Text;
using AutoDev.Edge.Security.Verification;

namespace AutoDev.Edge.Tests.Signatures;

/// <summary>Slack v0 request signing (spec Section 8.5), with the published example from Slack's documentation.</summary>
public sealed class SlackSignatureTests
{
    // Slack's documented example ("Verifying requests from Slack"): a public test vector, not a real secret.
    private const string Secret = "8f742231b10e8888abcd99yyyzzz85a5";
    private const string Timestamp = "1531420618";
    private const string Body =
        "token=xyzz0WbapA4vBCDEFasx0q6G&team_id=T1DC2JH3J&team_domain=testteamnow&channel_id=G8PSS9T3V&channel_name=foobar&user_id=U2CERLKJA" +
        "&user_name=roadrunner&command=%2Fwebhook-collect&text=&response_url=https%3A%2F%2Fhooks.slack.com%2Fcommands%2FT1DC2JH3J%2F397700885554" +
        "%2F96rGlfmibIGlgcZRskXaIFfN&trigger_id=398738663015.47445629121.803a0bc887a14d10d2c447fce8b6703c";
    private const string Expected = "v0=a2114d57b48eac39b9ad189dd8316235a7b4a8d21a10bd27519666489c69b503";

    private static readonly DateTimeOffset SentAt = DateTimeOffset.FromUnixTimeSeconds(1531420618);
    private static byte[] SecretBytes => Encoding.UTF8.GetBytes(Secret);
    private static byte[] BodyBytes => Encoding.UTF8.GetBytes(Body);

    [Fact]
    public void Computes_the_documented_signature() =>
        Assert.Equal(Expected, SlackRequestSignature.Compute(SecretBytes, Timestamp, BodyBytes));

    [Fact]
    public void Accepts_the_documented_request_inside_the_window() =>
        Assert.Equal(SignatureCheck.Valid, SlackRequestSignature.Verify(SecretBytes, Timestamp, Expected, BodyBytes, SentAt.AddMinutes(4)));

    [Fact]
    public void Accepts_uppercase_hex() =>
        Assert.Equal(SignatureCheck.Valid, SlackRequestSignature.Verify(SecretBytes, Timestamp, "v0=" + Expected[3..].ToUpperInvariant(), BodyBytes, SentAt));

    [Fact]
    public void Rejects_a_tampered_body() =>
        Assert.Equal(SignatureCheck.BadSignature, SlackRequestSignature.Verify(SecretBytes, Timestamp, Expected, Encoding.UTF8.GetBytes(Body + "&x=1"), SentAt));

    [Fact]
    public void Rejects_a_wrong_secret() =>
        Assert.Equal(SignatureCheck.BadSignature,
            SlackRequestSignature.Verify(Encoding.UTF8.GetBytes("not-the-secret"), Timestamp, Expected, BodyBytes, SentAt));

    [Theory]
    [InlineData(6)]
    [InlineData(-6)]
    public void Rejects_a_stale_or_future_timestamp(int minutes) =>
        Assert.Equal(SignatureCheck.Stale, SlackRequestSignature.Verify(SecretBytes, Timestamp, Expected, BodyBytes, SentAt.AddMinutes(minutes)));

    [Fact]
    public void A_replay_inside_the_window_still_verifies_so_the_inbox_key_must_dedupe_it()
    {
        // The signature cannot tell a replay from the original; Slack redeliveries are absorbed by slack:{team}:{event_id}.
        Assert.Equal(SignatureCheck.Valid, SlackRequestSignature.Verify(SecretBytes, Timestamp, Expected, BodyBytes, SentAt.AddMinutes(1)));
        Assert.Equal(SignatureCheck.Valid, SlackRequestSignature.Verify(SecretBytes, Timestamp, Expected, BodyBytes, SentAt.AddMinutes(2)));
    }

    [Theory]
    [InlineData(null, Expected, SignatureCheck.Missing)]
    [InlineData(Timestamp, null, SignatureCheck.Missing)]
    [InlineData("12ab", Expected, SignatureCheck.Malformed)]
    [InlineData(Timestamp, "v1=abc", SignatureCheck.Malformed)]
    [InlineData(Timestamp, "v0=short", SignatureCheck.Malformed)]
    public void Rejects_missing_or_malformed_headers(string? timestamp, string? signature, SignatureCheck expected) =>
        Assert.Equal(expected, SlackRequestSignature.Verify(SecretBytes, timestamp, signature, BodyBytes, SentAt));

    [Fact]
    public void Refuses_to_verify_without_a_secret() =>
        Assert.Throws<InvalidOperationException>(() => SlackRequestSignature.Verify([], Timestamp, Expected, BodyBytes, SentAt));
}
