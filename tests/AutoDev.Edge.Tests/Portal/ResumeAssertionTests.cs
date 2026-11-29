using System.Security.Claims;
using System.Security.Cryptography;
using AutoDev.ApprovalSigner.Minting;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Cases;
using AutoDev.Data.Inbox;
using AutoDev.Data.KillSwitches;
using AutoDev.Data.Ledger;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Inbox;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Signing;
using AutoDev.Edge.Security.Verification;
using AutoDev.Edge.Tests.Dispatcher;
using AutoDev.Edge.Tests.TestSupport;
using AutoDev.Portal;
using AutoDev.Portal.Actions;
using AutoDev.Portal.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace AutoDev.Edge.Tests.Portal;

/// <summary>
/// Lifting a K2 pause needs distinct APO and SEC assertions (spec Section 8.7). The two people may reach different portal
/// replicas, so the assertions live in the shared <see cref="IResumeAssertionStore"/>. Each replica is a separate
/// <see cref="PortalCommands"/>; the signer is the real minter, with its key from the run's <c>AutoDev:LocalKeys</c> section
/// and the portal trusting only the public half (plan C15). Keys are generated per test.
/// </summary>
public sealed class ResumeAssertionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
    private const string ApoOid = "0b1c2d3e-0000-4000-8000-0000000000a1";
    private const string SecOid = "0b1c2d3e-0000-4000-8000-0000000000b2";
    private const string PauseCommand = "pause_7";

    private readonly FakeTimeProvider _time = new(Now);
    private readonly byte[] _devKey = RandomNumberGenerator.GetBytes(32);
    private readonly InMemoryKillSwitchStore _switches = new();
    private readonly InMemoryResumeAssertionStore _assertions = new();
    private readonly InMemoryLedgerStore _ledger = new();
    private readonly EcdsaTokenSigner _actorKey;
    private readonly EcdsaTokenSigner _killSwitchKey = EcdsaTokenSigner.Generate("kill-switch-test", KeyPurpose.KillSwitch);
    private readonly TestBotFramework _bot = new();
    private readonly PortalIdentityOptions _oidc;
    private readonly IConfiguration _signerConfig;
    private readonly IConfiguration _portalConfig;

    public ResumeAssertionTests()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _signerConfig = Config(("AutoDev:LocalKeys:ActorToken:Pkcs8", Convert.ToBase64String(key.ExportPkcs8PrivateKey())));
        _portalConfig = Config(("AutoDev:LocalKeys:ActorToken:PublicKeySpki", Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
        _actorKey = LocalSigningKeys.TryCreateSigner(_signerConfig, KeyPurpose.ActorToken)!;
        _oidc = new PortalIdentityOptions { ClientId = "autodev-portal-test", LocalDevSigningKey = Convert.ToBase64String(_devKey) };
    }

    [Fact]
    public async Task A_k2_pause_lifts_when_apo_and_sec_assert_on_different_replicas()
    {
        KillSwitchState engaged = await EngageK2Async();
        PortalCommands replicaA = Replica(), replicaB = Replica();

        Assert.Equal("assertion_recorded", await replicaA.ResumeAsync(User(ApoOid), new ResumeForm { SwitchId = engaged.Id }, CancellationToken.None));
        Assert.Single(await _assertions.GetAsync(PauseCommand, Now, TestContext.Current.CancellationToken));
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("resumed", await replicaB.ResumeAsync(User(SecOid), new ResumeForm { SwitchId = engaged.Id }, CancellationToken.None));

        Assert.Empty(await _switches.GetActiveAsync(TestContext.Current.CancellationToken));
        Assert.Empty(await _assertions.GetAsync(PauseCommand, _time.GetUtcNow(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_expired_assertion_does_not_count_and_is_purged()
    {
        KillSwitchState engaged = await EngageK2Async();
        Assert.Equal("assertion_recorded", await Replica().ResumeAsync(User(ApoOid), new ResumeForm { SwitchId = engaged.Id }, CancellationToken.None));

        _time.Advance(VerifiedActorToken.MaxLifetime + TimeSpan.FromSeconds(1));
        Assert.Equal("assertion_recorded", await Replica().ResumeAsync(User(SecOid), new ResumeForm { SwitchId = engaged.Id }, CancellationToken.None));

        Assert.Single(await _switches.GetActiveAsync(TestContext.Current.CancellationToken));
        Assert.Equal(SecOid, Assert.Single(await _assertions.GetAsync(PauseCommand, _time.GetUtcNow(), TestContext.Current.CancellationToken)).ActorOid);
        Assert.Equal(1, await _assertions.PurgeExpiredAsync(_time.GetUtcNow() + VerifiedActorToken.MaxLifetime, TestContext.Current.CancellationToken));
    }

    private Task<KillSwitchState> EngageK2Async() =>
        _switches.EngageAsync(new KillSwitchEngagement(PauseLevel.K2, KillSwitchScope.Global, "drill", Now, PauseCommand), TestContext.Current.CancellationToken);

    /// <summary>One portal replica; only the assertion store, kill-switch store and ledger are shared.</summary>
    private PortalCommands Replica()
    {
        var directory = new InMemoryActorDirectory(new DirectoryOptions
        {
            LocalRoles = { [ApoOid] = [nameof(ActorRole.AiPlatformOwner)], [SecOid] = [nameof(ActorRole.SecurityChampion)] },
        });
        var signerOptions = new SignerOptions { Tenant = "ssi-core" };
        var minter = new ActorTokenMinter(_actorKey,
            new ChatClickVerifier(TestSlack.Options(), TestBotFramework.Options(), new BotFrameworkTokenValidator(_bot.Metadata, TestBotFramework.Options(), _time), _time),
            new PortalTokenValidator(new LocalDevPortalTokenKeys(_devKey), _oidc, _time),
            directory, _ledger, new RejectionTracker(signerOptions), signerOptions, _oidc, _time, NullLogger<ActorTokenMinter>.Instance);
        var inbox = new InboxWriter(new InMemoryInboxStore(), Substitute.For<IRawPayloadStore>(), _time);
        return new PortalCommands(new FakeEdgeWorkflowClient(), new InProcessSigner(minter), inbox, new InMemoryCaseReadModel(), _switches, _ledger, _assertions,
            new LocalKeysTrustedKeySource(_portalConfig, _time), _killSwitchKey, Options.Create(new PortalOptions { Tenant = "ssi-core" }), _oidc,
            Config(("AutoDev:Mode", "Local")), _time);
    }

    /// <summary>A signed-in operator who completed step-up a minute ago.</summary>
    private HttpContext User(string oid) => new DefaultHttpContext
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(PortalClaims.ObjectId, oid),
            new Claim(PortalClaims.AuthTime, _time.GetUtcNow().AddMinutes(-1).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new Claim(PortalClaims.AuthMethods, "mfa"),
            new Claim(PortalClaims.AuthContexts, _oidc.StepUpAuthContext),
        ], "test")),
    };

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => KeyValuePair.Create(v.Key, (string?)v.Value))).Build();

    public void Dispose()
    {
        _actorKey.Dispose();
        _killSwitchKey.Dispose();
        _bot.Dispose();
    }
}
