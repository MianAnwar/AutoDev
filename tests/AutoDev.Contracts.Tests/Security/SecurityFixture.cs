using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Tests.Security;

/// <summary>Fresh test keys per test class; nothing is persisted.</summary>
public sealed class SecurityFixture : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 11, 3, 15, 29, 26, TimeSpan.Zero);

    public EcdsaTokenSigner ApprovalSigner { get; } = EcdsaTokenSigner.Generate("kid-signer-1", KeyPurpose.ActorToken);
    public EcdsaTokenSigner Dispatcher { get; } = EcdsaTokenSigner.Generate("kid-dispatcher-1", KeyPurpose.SignalEnvelope);
    public EcdsaTokenSigner KillSwitch { get; } = EcdsaTokenSigner.Generate("kid-killswitch-1", KeyPurpose.KillSwitch);
    public EcdsaTokenSigner LeaseSigner { get; } = EcdsaTokenSigner.Generate("kid-lease-1", KeyPurpose.LeaseSignal);
    public EcdsaTokenSigner Rogue { get; } = EcdsaTokenSigner.Generate("kid-signer-1", KeyPurpose.ActorToken);

    public TrustedKeys Keys => new([
        ApprovalSigner.ToTrustedKey(Now.AddDays(-1), Now.AddDays(30)),
        Dispatcher.ToTrustedKey(Now.AddDays(-1), Now.AddDays(30)),
        KillSwitch.ToTrustedKey(Now.AddDays(-1), Now.AddDays(30)),
        LeaseSigner.ToTrustedKey(Now.AddDays(-1), Now.AddDays(30)),
    ]);

    public static VerifiedActor Actor(string oid, ActorRole[] roles, string action = ActorActions.GateDecide, string subject = "case/AD-2026-004211/gate/2",
        string? nonce = "nonce-1", DateTimeOffset? issuedAt = null, TimeSpan? lifetime = null, DateTimeOffset? authTime = null) =>
        new(oid, roles, action, subject, nonce, new string('d', 64), IdentitySource.Slack, issuedAt ?? Now, (issuedAt ?? Now) + (lifetime ?? TimeSpan.FromMinutes(5)),
            authTime, authTime is null ? [] : ["pwd", "mfa"], authTime is null ? [] : ["c1"], "", $"jti-{oid}");

    public void Dispose()
    {
        ApprovalSigner.Dispose();
        Dispatcher.Dispose();
        KillSwitch.Dispose();
        LeaseSigner.Dispose();
        Rogue.Dispose();
    }
}
