using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Contracts.Tests.Support;

namespace AutoDev.Contracts.Tests.Security;

/// <summary>Signed envelopes on state-changing signals and <c>RegisterMessage</c> (spec Section 4.6).</summary>
public sealed class EnvelopeTests(SecurityFixture keys) : IClassFixture<SecurityFixture>
{
    private static readonly DateTimeOffset Now = SecurityFixture.Now;

    private static PrEvent Event => new(Samples.CaseId, "d-1", PrEventKind.ReviseCommand, Samples.Repo, 812, Samples.Pin.BaseSha, Now, 99001, "mchen");

    private async Task<PrEvent> SignedEventAsync() =>
        Event with { Envelope = await SignalEnvelopes.SignAsync(Event, keys.Dispatcher, Now, TimeSpan.FromHours(1), "n-1", TestContext.Current.CancellationToken) };

    [Fact]
    public async Task Good_envelope_verifies_after_a_payload_round_trip()
    {
        PrEvent signed = await SignedEventAsync();
        var converter = Temporalio.Converters.DataConverter.Default.PayloadConverter;
        var back = (PrEvent)converter.ToValue(converter.ToPayload(signed), typeof(PrEvent))!;

        Assert.Equal(EnvelopeCheck.Valid, SignalEnvelopes.Verify(back, keys.Keys, Now.AddMinutes(10)));
    }

    [Fact]
    public async Task Forged_field_unsigned_expired_and_wrong_key_are_rejected()
    {
        PrEvent signed = await SignedEventAsync();

        Assert.Equal(EnvelopeCheck.BadSignature, SignalEnvelopes.Verify(signed with { HeadSha = "evil" }, keys.Keys, Now));
        Assert.Equal(EnvelopeCheck.BadSignature, SignalEnvelopes.Verify(signed with { CaseId = "AD-2026-000999" }, keys.Keys, Now));
        Assert.Equal(EnvelopeCheck.Missing, SignalEnvelopes.Verify(Event, keys.Keys, Now));
        Assert.Equal(EnvelopeCheck.Expired, SignalEnvelopes.Verify(signed, keys.Keys, Now.AddHours(2)));
        Assert.Equal(EnvelopeCheck.NotYetValid, SignalEnvelopes.Verify(signed, keys.Keys, Now.AddMinutes(-5)));
        Assert.Equal(EnvelopeCheck.UnknownKey, SignalEnvelopes.Verify(signed, TrustedKeys.Empty, Now));
        Assert.Equal(EnvelopeCheck.Malformed, SignalEnvelopes.Verify(signed with { Envelope = signed.Envelope! with { Signature = "!!" } }, keys.Keys, Now));
    }

    [Fact]
    public async Task A_key_may_sign_only_its_own_message_kinds()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentException>(() => SignalEnvelopes.SignAsync(Event, keys.LeaseSigner, Now, TimeSpan.FromHours(1), "n", ct));

        // A lease-signal key relabelled as a dispatcher key is still checked by the trusted key's purpose.
        using var relabelled = EcdsaTokenSigner.Generate("kid-lease-1", KeyPurpose.SignalEnvelope);
        var envelope = await SignalEnvelopes.SignAsync(Event, relabelled, Now, TimeSpan.FromHours(1), "n", ct);
        Assert.Equal(EnvelopeCheck.WrongPurpose, SignalEnvelopes.Verify(Event with { Envelope = envelope }, keys.Keys, Now));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => SignalEnvelopes.SignAsync(Event, keys.Dispatcher, Now, TimeSpan.FromDays(4), "n", ct));
    }

    [Fact]
    public async Task Pause_lease_and_register_message_envelopes_verify()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var pause = new PauseCommand("pc-1", PauseLevel.K2, new KillSwitchScope(KillSwitchScopeKind.Repo, Samples.Repo.FullName()), "phi_egressed", Now);
        pause = pause with { Envelope = await SignalEnvelopes.SignAsync(pause, keys.KillSwitch, Now, TimeSpan.FromHours(24), "n-p", ct) };
        Assert.True(pause.VerifySignature(keys.Keys, Now.AddHours(3)));
        Assert.False((pause with { Level = PauseLevel.K3 }).VerifySignature(keys.Keys, Now));

        RepoLease grant = Samples.Lease with { Envelope = null };
        grant = grant with { Envelope = await SignalEnvelopes.SignAsync(grant, keys.LeaseSigner, Now, TimeSpan.FromHours(6), "n-l", ct) };
        Assert.Equal(EnvelopeCheck.Valid, SignalEnvelopes.Verify(grant, keys.Keys, Now));
        Assert.Equal(EnvelopeCheck.BadSignature, SignalEnvelopes.Verify(grant with { Paths = ["src/other.cs"] }, keys.Keys, Now));

        var message = new InboundMessage(Samples.CaseId, Samples.Channel.ThreadKey(), Samples.Inbox, InboundMessageKind.FirstMessage, Now, "oid-okafor");
        message = message with { Envelope = await SignalEnvelopes.SignAsync(message, keys.Dispatcher, Now, TimeSpan.FromHours(1), "n-m", ct) };
        Assert.Equal(EnvelopeCheck.Valid, SignalEnvelopes.Verify(message, keys.Keys, Now));
        Assert.Equal(KeyPurpose.LeaseSignal, SignalEnvelopes.PurposeFor(WorkflowMessages.Case.LeaseLost));
    }

    [Fact]
    public void Canonical_encoding_is_unambiguous()
    {
        Assert.NotEqual(CanonicalEncoding.Encode(["ab", "c"]), CanonicalEncoding.Encode(["a", "bc"]));
        Assert.NotEqual(CanonicalEncoding.Encode([null]), CanonicalEncoding.Encode([""]));
        Assert.Equal("2:ab;1:c;~;"u8.ToArray(), CanonicalEncoding.Encode(["ab", "c", null]));
    }

    [Fact]
    public void Sandbox_run_tokens_bind_sandbox_run_and_attempt()
    {
        byte[] key = new byte[32];
        string token = SandboxRunTokens.Derive(key, "sbx-1", "ar_1", 2);
        Assert.True(SandboxRunTokens.Matches(token, SandboxRunTokens.Hash(token)));
        Assert.NotEqual(token, SandboxRunTokens.Derive(key, "sbx-1", "ar_1", 1));
        Assert.False(SandboxRunTokens.Matches(SandboxRunTokens.Derive(key, "sbx-1", "ar_1", 1), SandboxRunTokens.Hash(token)));
        Assert.Throws<ArgumentException>(() => SandboxRunTokens.Derive(new byte[16], "s", "a", 1));
    }
}
