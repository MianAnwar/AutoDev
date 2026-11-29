using System.Buffers.Text;
using System.Text;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Tests.Security;

/// <summary><c>VerifiedActor</c> tokens (spec Sections 4.6 and 8.5): ES256, at most 5 minutes, bound to action, subject and nonce.</summary>
public sealed class ActorTokenTests(SecurityFixture keys) : IClassFixture<SecurityFixture>
{
    private static readonly DateTimeOffset Now = SecurityFixture.Now;
    private static readonly ActorRole[] Approver = [ActorRole.PlanApprover];

    [Fact]
    public async Task Good_token_verifies_and_round_trips_its_claims()
    {
        string token = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), keys.ApprovalSigner, TestContext.Current.CancellationToken);

        VerifiedActor? actor = VerifiedActorToken.Verify(token, keys.Keys, Now.AddMinutes(1));

        Assert.NotNull(actor);
        Assert.Equal("oid-chen", actor.EntraOid);
        Assert.Equal(Approver, actor.Roles);
        Assert.Equal("kid-signer-1", actor.KeyId);
        Assert.Equal(actor, VerifiedActorToken.Read(token) with { Roles = actor.Roles, AuthMethods = actor.AuthMethods, AuthContexts = actor.AuthContexts });
        Assert.NotNull(VerifiedActorToken.VerifyBound(token, keys.Keys, Now, ActorActions.GateDecide, "case/AD-2026-004211/gate/2", "nonce-1"));
    }

    [Fact]
    public async Task Forged_payload_fails_the_signature()
    {
        string token = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), keys.ApprovalSigner, TestContext.Current.CancellationToken);
        string[] parts = token.Split('.');
        string payload = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])).Replace("oid-chen", "oid-evil");
        string forged = $"{parts[0]}.{Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload))}.{parts[2]}";

        Assert.False(VerifiedActorToken.TryVerify(forged, keys.Keys, Now, out _, out TokenRejection reason));
        Assert.Equal(TokenRejection.BadSignature, reason);
    }

    [Fact]
    public async Task Expired_and_not_yet_valid_tokens_are_rejected()
    {
        string token = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), keys.ApprovalSigner, TestContext.Current.CancellationToken);

        Assert.False(VerifiedActorToken.TryVerify(token, keys.Keys, Now.AddMinutes(5), out _, out TokenRejection expired));
        Assert.Equal(TokenRejection.Expired, expired);
        Assert.False(VerifiedActorToken.TryVerify(token, keys.Keys, Now.AddMinutes(-2), out _, out TokenRejection early));
        Assert.Equal(TokenRejection.NotYetValid, early);
        Assert.NotNull(VerifiedActorToken.Verify(token, keys.Keys, Now.AddSeconds(-30)));
    }

    [Fact]
    public async Task Wrong_key_unknown_key_and_wrong_purpose_are_rejected()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string rogue = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), keys.Rogue, ct);
        Assert.False(VerifiedActorToken.TryVerify(rogue, keys.Keys, Now, out _, out TokenRejection wrongKey));
        Assert.Equal(TokenRejection.BadSignature, wrongKey);

        Assert.False(VerifiedActorToken.TryVerify(rogue, TrustedKeys.Empty, Now, out _, out TokenRejection unknown));
        Assert.Equal(TokenRejection.UnknownKey, unknown);

        // A compromised dispatcher key must not mint approvals.
        using var dispatcherAsSigner = EcdsaTokenSigner.Generate("kid-dispatcher-1", KeyPurpose.ActorToken);
        string fromDispatcher = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), dispatcherAsSigner, ct);
        Assert.False(VerifiedActorToken.TryVerify(fromDispatcher, keys.Keys, Now, out _, out TokenRejection purpose));
        Assert.Equal(TokenRejection.WrongPurpose, purpose);
        await Assert.ThrowsAsync<ArgumentException>(() => VerifiedActorToken.CreateAsync(SecurityFixture.Actor("x", Approver), keys.Dispatcher, ct));

        var retired = new TrustedKeys([keys.ApprovalSigner.ToTrustedKey(Now.AddDays(-10), Now.AddDays(-1))]);
        string token = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), keys.ApprovalSigner, ct);
        Assert.False(VerifiedActorToken.TryVerify(token, retired, Now, out _, out TokenRejection window));
        Assert.Equal(TokenRejection.KeyNotValidAtTime, window);
    }

    [Fact]
    public async Task Binding_lifetime_and_malformed_tokens_are_enforced()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        string token = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), keys.ApprovalSigner, ct);
        Assert.False(VerifiedActorToken.TryVerifyBound(token, keys.Keys, Now, ActorActions.GateDecide, "case/AD-2026-004211/gate/3", "nonce-1", out _, out var subject));
        Assert.Equal(TokenRejection.WrongSubject, subject);
        Assert.False(VerifiedActorToken.TryVerifyBound(token, keys.Keys, Now, ActorActions.GateDecide, "case/AD-2026-004211/gate/2", "nonce-2", out _, out var nonce));
        Assert.Equal(TokenRejection.WrongNonce, nonce);
        Assert.False(VerifiedActorToken.TryVerifyBound(token, keys.Keys, Now, ActorActions.CaseCancel, "case/AD-2026-004211/gate/2", null, out _, out var action));
        Assert.Equal(TokenRejection.WrongAction, action);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            VerifiedActorToken.CreateAsync(SecurityFixture.Actor("x", Approver, lifetime: TimeSpan.FromMinutes(10)), keys.ApprovalSigner, ct));
        Assert.False(VerifiedActorToken.TryVerify("not.a.token", keys.Keys, Now, out _, out TokenRejection malformed));
        Assert.Equal(TokenRejection.Malformed, malformed);
        Assert.False(VerifiedActorToken.TryVerify(null, keys.Keys, Now, out _, out TokenRejection missing));
        Assert.Equal(TokenRejection.Missing, missing);
    }

    [Fact]
    public void Step_up_needs_mfa_and_a_recent_authentication_context()
    {
        VerifiedActor recent = SecurityFixture.Actor("oid-kim", [ActorRole.EngineeringManager], authTime: Now.AddMinutes(-4));
        VerifiedActor stale = SecurityFixture.Actor("oid-kim", [ActorRole.EngineeringManager], authTime: Now.AddMinutes(-11));
        VerifiedActor none = SecurityFixture.Actor("oid-kim", [ActorRole.EngineeringManager]);

        Assert.True(recent.HasStepUpWithin(TimeSpan.FromMinutes(10), Now));
        Assert.False(stale.HasStepUpWithin(TimeSpan.FromMinutes(10), Now));
        Assert.False(none.HasStepUpWithin(TimeSpan.FromMinutes(10), Now));
        Assert.False((recent with { AuthMethods = ["pwd"] }).HasStepUpWithin(TimeSpan.FromMinutes(10), Now));
    }
}
