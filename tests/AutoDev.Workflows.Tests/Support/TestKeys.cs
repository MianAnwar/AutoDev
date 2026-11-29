using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>
/// Keys generated per test run (never persisted): one ES256 signer per <see cref="KeyPurpose"/>, and the matching
/// trusted keys that <c>GetTrustedKeys</c> returns.
/// </summary>
public sealed class TestKeys : IDisposable
{
    private static readonly DateTimeOffset NotBefore = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset NotAfter = new(2100, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public EcdsaTokenSigner Actor { get; } = EcdsaTokenSigner.Generate("test-actor", KeyPurpose.ActorToken);
    public EcdsaTokenSigner Dispatcher { get; } = EcdsaTokenSigner.Generate("test-dispatcher", KeyPurpose.SignalEnvelope);
    public EcdsaTokenSigner Lease { get; } = EcdsaTokenSigner.Generate("test-lease", KeyPurpose.LeaseSignal);
    public EcdsaTokenSigner KillSwitch { get; } = EcdsaTokenSigner.Generate("test-killswitch", KeyPurpose.KillSwitch);

    /// <summary>A signer whose key is not trusted, for forgery tests.</summary>
    public EcdsaTokenSigner Forger { get; } = EcdsaTokenSigner.Generate("test-actor", KeyPurpose.ActorToken);

    public TrustedKeys Trusted => new([.. new[] { Actor, Dispatcher, Lease, KillSwitch }.Select(s => s.ToTrustedKey(NotBefore, NotAfter))]);

    /// <summary>
    /// Mints a <c>VerifiedActor</c> token issued at <paramref name="now"/>, valid 5 minutes. <paramref name="decision"/> is the
    /// <c>dec</c> claim and <paramref name="option"/> the <c>opt</c> claim, which only <c>gate.decide</c> tokens carry.
    /// </summary>
    public Task<string> TokenAsync(string oid, string action, string subject, DateTimeOffset now, IReadOnlyList<ActorRole>? roles = null,
        string? nonce = null, IdentitySource source = IdentitySource.Portal, bool stepUp = true, EcdsaTokenSigner? signer = null,
        string? cardChannel = null, string? cardMessageId = null, DecisionKind? decision = null, string? option = null, string authContext = "c1") =>
        VerifiedActorToken.CreateAsync(new VerifiedActor(oid, roles ?? [], action, subject, nonce, new string('a', 64), source,
            now, now.AddMinutes(5), stepUp ? now.AddMinutes(-1) : null, stepUp ? ["mfa", "pwd"] : ["pwd"], stepUp ? [authContext] : [],
            "test-actor", $"jti-{Guid.NewGuid():N}", cardChannel, cardMessageId, decision, option), signer ?? Actor);

    /// <summary>Signs <paramref name="message"/> with the signer of its purpose.</summary>
    public async Task<SignedEnvelope> SignAsync(ISignedMessage message, DateTimeOffset now, EcdsaTokenSigner? signer = null)
    {
        EcdsaTokenSigner chosen = signer ?? message.EnvelopePurpose() switch
        {
            KeyPurpose.SignalEnvelope => Dispatcher,
            KeyPurpose.LeaseSignal => Lease,
            KeyPurpose.KillSwitch => KillSwitch,
            _ => Actor,
        };
        return await SignalEnvelopes.SignAsync(message, chosen, now, TimeSpan.FromHours(24), $"n-{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        Actor.Dispose();
        Dispatcher.Dispose();
        Lease.Dispose();
        KillSwitch.Dispose();
        Forger.Dispose();
    }
}
