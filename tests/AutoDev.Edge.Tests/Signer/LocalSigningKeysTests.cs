using System.Security.Cryptography;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Edge.Security.Signing;
using Microsoft.Extensions.Configuration;

namespace AutoDev.Edge.Tests.Signer;

/// <summary>
/// Local-mode keys shared by one run's processes (spec Sections 4.6 and 8.5; plan C15): the AppHost generates a P-256 key
/// per purpose, the signing process loads the private half with <c>FromPkcs8</c>, and every verifier trusts the public half
/// from the same <c>AutoDev:LocalKeys</c> section. Keys here are generated per test; nothing is a real secret.
/// </summary>
public sealed class LocalSigningKeysTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_run_key_signs_in_one_process_and_verifies_in_another()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        IConfiguration signerProcess = Config(new()
        {
            ["AutoDev:LocalKeys:ActorToken:KeyId"] = "run-7-actor",
            ["AutoDev:LocalKeys:ActorToken:Pkcs8"] = Convert.ToBase64String(key.ExportPkcs8PrivateKey()),
        });
        IConfiguration workerProcess = Config(new()
        {
            ["AutoDev:LocalKeys:ActorToken:KeyId"] = "run-7-actor",
            ["AutoDev:LocalKeys:ActorToken:PublicKeySpki"] = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),
        });

        using ServiceProvider services = new ServiceCollection().AddAutoDevTokenSigner(signerProcess, "AutoDev:ApprovalSigner:Key", KeyPurpose.ActorToken)
            .BuildServiceProvider();
        ITokenSigner signer = services.GetRequiredKeyedService<ITokenSigner>(KeyPurpose.ActorToken);
        string token = await VerifiedActorToken.CreateAsync(Actor(signer.KeyId), signer, TestContext.Current.CancellationToken);
        var trusted = new TrustedKeys(LocalSigningKeys.PublicKeys(workerProcess, Now.AddHours(-1), Now.AddDays(1)));

        Assert.Equal("run-7-actor", signer.KeyId);
        Assert.True(VerifiedActorToken.TryVerify(token, trusted, Now, out VerifiedActor? actor, out _));
        Assert.Equal("oid-1", actor!.EntraOid);
    }

    [Fact]
    public void Without_the_section_local_mode_generates_a_key_per_process()
    {
        using ServiceProvider services = new ServiceCollection().AddAutoDevTokenSigner(Config(new()), "AutoDev:Dispatcher:EnvelopeKey", KeyPurpose.SignalEnvelope)
            .BuildServiceProvider();
        ITokenSigner signer = services.GetRequiredKeyedService<ITokenSigner>(KeyPurpose.SignalEnvelope);

        Assert.Equal("local-signalenvelope", signer.KeyId);
        Assert.Empty(LocalSigningKeys.PublicKeys(Config(new()), Now, Now.AddDays(1)));
    }

    [Fact]
    public void Public_keys_cover_each_configured_purpose_and_derive_from_the_private_key()
    {
        using var actor = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var envelope = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        IConfiguration config = Config(new()
        {
            ["AutoDev:LocalKeys:ActorToken:Pkcs8"] = Convert.ToBase64String(actor.ExportPkcs8PrivateKey()),
            ["AutoDev:LocalKeys:SignalEnvelope:PublicKeySpki"] = Convert.ToBase64String(envelope.ExportSubjectPublicKeyInfo()),
        });

        IReadOnlyList<TrustedKey> keys = LocalSigningKeys.PublicKeys(config, Now, Now.AddDays(1));

        Assert.Equal([KeyPurpose.ActorToken, KeyPurpose.SignalEnvelope], keys.Select(k => k.Purpose));
        Assert.Equal(Convert.ToBase64String(actor.ExportSubjectPublicKeyInfo()), keys[0].PublicKeySpki);
        Assert.Equal("local-actortoken", keys[0].KeyId);
        Assert.Null(LocalSigningKeys.TryCreateSigner(config, KeyPurpose.SignalEnvelope));
    }

    [Fact]
    public void Production_refuses_private_keys_in_the_local_section()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        IConfiguration config = Config(new()
        {
            ["AutoDev:Mode"] = "Production",
            ["AutoDev:Dispatcher:EnvelopeKey:KeyId"] = "dispatcher-1",
            ["AutoDev:Dispatcher:EnvelopeKey:KeyUri"] = "https://kv-autodev-test.vault.azure.net/keys/dispatcher/1",
            ["AutoDev:LocalKeys:SignalEnvelope:Pkcs8"] = Convert.ToBase64String(key.ExportPkcs8PrivateKey()),
        });

        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddAutoDevTokenSigner(config, "AutoDev:Dispatcher:EnvelopeKey", KeyPurpose.SignalEnvelope));
    }

    [Fact]
    public void A_key_on_another_curve_or_a_public_half_that_does_not_match_is_refused()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.Throws<ArgumentException>(() => LocalSigningKeys.TryCreateSigner(
            Config(new() { ["AutoDev:LocalKeys:ActorToken:Pkcs8"] = Convert.ToBase64String(p384.ExportPkcs8PrivateKey()) }), KeyPurpose.ActorToken));
        Assert.Throws<InvalidOperationException>(() => LocalSigningKeys.PublicKeys(
            Config(new() { ["AutoDev:LocalKeys:KillSwitch:PublicKeySpki"] = Convert.ToBase64String(p384.ExportSubjectPublicKeyInfo()) }), Now, Now));
        Assert.Throws<InvalidOperationException>(() => LocalSigningKeys.PublicKeys(Config(new()
        {
            ["AutoDev:LocalKeys:ActorToken:Pkcs8"] = Convert.ToBase64String(key.ExportPkcs8PrivateKey()),
            ["AutoDev:LocalKeys:ActorToken:PublicKeySpki"] = Convert.ToBase64String(other.ExportSubjectPublicKeyInfo()),
        }), Now, Now));
    }

    private static VerifiedActor Actor(string keyId) =>
        new("oid-1", [ActorRole.PlanApprover], ActorActions.CaseCancel, "case/AD-2026-000001", null, new string('a', 64), IdentitySource.Portal, Now,
            Now.AddMinutes(5), null, [], [], keyId, "tok_local");

    private static IConfiguration Config(Dictionary<string, string?> values) => new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
