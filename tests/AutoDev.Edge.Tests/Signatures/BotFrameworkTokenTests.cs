using System.Security.Cryptography;
using AutoDev.Edge.Security.Verification;
using AutoDev.Edge.Tests.TestSupport;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;

namespace AutoDev.Edge.Tests.Signatures;

/// <summary>Bot Connector JWT validation against locally generated metadata (spec Section 8.5).</summary>
public sealed class BotFrameworkTokenTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);
    private readonly TestBotFramework _bot = new();
    private readonly FakeTimeProvider _time = new(Now);

    private BotFrameworkTokenValidator Validator(TeamsOptions? options = null) => new(_bot.Metadata, options ?? TestBotFramework.Options(), _time);

    [Fact]
    public async Task Accepts_a_valid_token()
    {
        BotTokenCheck check = await Validator().ValidateAsync("Bearer " + _bot.CreateToken(Now), TestBotFramework.ServiceUrl, "msteams", TestContext.Current.CancellationToken);
        Assert.True(check.IsValid, check.Reason);
    }

    [Fact]
    public async Task Rejects_the_wrong_audience()
    {
        BotTokenCheck check = await Validator().ValidateAsync("Bearer " + _bot.CreateToken(Now, audience: "another-bot"), TestBotFramework.ServiceUrl, "msteams", TestContext.Current.CancellationToken);
        Assert.Equal("invalid_token", check.Reason);
    }

    [Fact]
    public async Task Rejects_a_service_url_that_does_not_match_the_activity()
    {
        BotTokenCheck check = await Validator().ValidateAsync("Bearer " + _bot.CreateToken(Now), "https://attacker.example/", "msteams", TestContext.Current.CancellationToken);
        Assert.Equal("service_url_mismatch", check.Reason);
    }

    [Fact]
    public async Task Rejects_an_expired_token_beyond_the_skew()
    {
        string token = _bot.CreateToken(Now, lifetime: TimeSpan.FromMinutes(10));
        _time.Advance(TimeSpan.FromMinutes(16));
        BotTokenCheck check = await Validator().ValidateAsync("Bearer " + token, TestBotFramework.ServiceUrl, "msteams", TestContext.Current.CancellationToken);
        Assert.Equal("invalid_token", check.Reason);
    }

    [Fact]
    public async Task Rejects_a_token_signed_by_an_unknown_key()
    {
        using RSA other = RSA.Create(2048);
        string token = _bot.CreateToken(Now, signingKey: new RsaSecurityKey(other) { KeyId = "bf-test-key" });
        BotTokenCheck check = await Validator().ValidateAsync("Bearer " + token, TestBotFramework.ServiceUrl, "msteams", TestContext.Current.CancellationToken);
        Assert.Equal("invalid_token", check.Reason);
    }

    [Fact]
    public async Task Rejects_a_key_not_endorsed_for_the_channel()
    {
        BotTokenCheck check = await Validator().ValidateAsync("Bearer " + _bot.CreateToken(Now), TestBotFramework.ServiceUrl, "webchat", TestContext.Current.CancellationToken);
        Assert.Equal("key_not_endorsed", check.Reason);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Basic abc")]
    public async Task Rejects_a_missing_bearer_token(string? header) =>
        Assert.Equal("missing_token", (await Validator().ValidateAsync(header, TestBotFramework.ServiceUrl, "msteams", TestContext.Current.CancellationToken)).Reason);

    [Fact]
    public async Task Refuses_to_run_without_an_app_id() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Validator(new TeamsOptions()).ValidateAsync("Bearer x", "u", "msteams", TestContext.Current.CancellationToken));

    public void Dispose() => _bot.Dispose();
}
