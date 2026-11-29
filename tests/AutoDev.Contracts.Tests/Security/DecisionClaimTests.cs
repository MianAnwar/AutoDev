using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Tests.Security;

/// <summary>
/// The <c>dec</c> claim binds a <c>gate.decide</c> token to one decision (spec Section 4.6), and Local-mode signers load the
/// AppHost's per-run key from PKCS#8.
/// </summary>
public sealed class DecisionClaimTests(SecurityFixture keys) : IClassFixture<SecurityFixture>
{
    private const string GateId = "case/AD-2026-004211/gate/2";
    private static readonly DateTimeOffset Now = SecurityFixture.Now;
    private static readonly ActorRole[] Approver = [ActorRole.PlanApprover];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_decision_token_verifies_only_for_its_own_decision()
    {
        VerifiedActor actor = SecurityFixture.Actor("oid-chen", Approver) with { Decision = DecisionKind.Approve };
        string token = await VerifiedActorToken.CreateAsync(actor, keys.ApprovalSigner, Ct);

        Assert.True(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, out VerifiedActor? verified, out _));
        Assert.Equal(DecisionKind.Approve, verified.Decision);
        Assert.Equal(DecisionKind.Approve, VerifiedActorToken.Read(token).Decision);

        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Reject, out VerifiedActor? swapped, out TokenRejection reason));
        Assert.Null(swapped);
        Assert.Equal(TokenRejection.WrongDecision, reason);
        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-2", DecisionKind.Approve, out _, out TokenRejection nonce));
        Assert.Equal(TokenRejection.WrongNonce, nonce);
    }

    [Fact]
    public async Task A_decide_token_without_dec_is_rejected_by_the_decision_check_but_not_by_the_bound_check()
    {
        string token = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), keys.ApprovalSigner, Ct);

        Assert.NotNull(VerifiedActorToken.VerifyBound(token, keys.Keys, Now, ActorActions.GateDecide, GateId, "nonce-1"));
        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, out _, out TokenRejection reason));
        Assert.Equal(TokenRejection.WrongDecision, reason);
        Assert.DoesNotContain("\"dec\"", PayloadJson(token));
    }

    [Fact]
    public async Task Only_gate_decide_tokens_may_carry_a_decision()
    {
        VerifiedActor cancel = SecurityFixture.Actor("oid-chen", Approver, ActorActions.CaseCancel, "case/AD-2026-004211", null) with { Decision = DecisionKind.Approve };
        await Assert.ThrowsAsync<ArgumentException>(() => VerifiedActorToken.CreateAsync(cancel, keys.ApprovalSigner, Ct));

        // A correctly signed token that smuggles dec into another action is malformed.
        string plain = await VerifiedActorToken.CreateAsync(cancel with { Decision = null }, keys.ApprovalSigner, Ct);
        JsonObject payload = JsonNode.Parse(PayloadJson(plain))!.AsObject();
        payload["dec"] = "Approve";
        string smuggled = await ResignAsync(plain, payload.ToJsonString());

        Assert.False(VerifiedActorToken.TryVerify(smuggled, keys.Keys, Now, out _, out TokenRejection reason));
        Assert.Equal(TokenRejection.Malformed, reason);
    }

    [Fact]
    public async Task An_unknown_decision_value_is_malformed()
    {
        string token = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver) with { Decision = DecisionKind.Reject }, keys.ApprovalSigner, Ct);
        string bogus = await ResignAsync(token, PayloadJson(token).Replace("\"Reject\"", "\"Merge\""));

        Assert.False(VerifiedActorToken.TryVerify(bogus, keys.Keys, Now, out _, out TokenRejection reason));
        Assert.Equal(TokenRejection.Malformed, reason);
    }

    [Fact]
    public async Task A_pkcs8_key_signs_tokens_that_its_public_half_verifies()
    {
        using var source = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using EcdsaTokenSigner signer = EcdsaTokenSigner.FromPkcs8("kid-local-1", KeyPurpose.ActorToken, Convert.ToBase64String(source.ExportPkcs8PrivateKey()));

        Assert.Equal(Convert.ToBase64String(source.ExportSubjectPublicKeyInfo()), signer.PublicKeySpki);
        Assert.Equal(("kid-local-1", KeyPurpose.ActorToken), (signer.KeyId, signer.Purpose));
        string token = await VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver), signer, Ct);
        Assert.NotNull(VerifiedActorToken.Verify(token, new TrustedKeys([signer.ToTrustedKey(Now.AddDays(-1), Now.AddDays(1))]), Now));
    }

    [Fact]
    public void A_pkcs8_key_that_is_not_p256_or_not_pkcs8_is_refused()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<ArgumentException>(() => EcdsaTokenSigner.FromPkcs8("kid", KeyPurpose.ActorToken, Convert.ToBase64String(p384.ExportPkcs8PrivateKey())));
        Assert.Throws<ArgumentException>(() => EcdsaTokenSigner.FromPkcs8("kid", KeyPurpose.ActorToken, "not base64!"));
        Assert.Throws<ArgumentException>(() => EcdsaTokenSigner.FromPkcs8("kid", KeyPurpose.ActorToken, Convert.ToBase64String(new byte[64])));
        using var p256 = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Throws<ArgumentException>(() => EcdsaTokenSigner.FromPkcs8(" ", KeyPurpose.ActorToken, Convert.ToBase64String(p256.ExportPkcs8PrivateKey())));
    }

    private static string PayloadJson(string token) => Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token.Split('.')[1]));

    private async Task<string> ResignAsync(string token, string payloadJson)
    {
        string signingInput = token.Split('.')[0] + "." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payloadJson));
        byte[] signature = await keys.ApprovalSigner.SignAsync(Encoding.ASCII.GetBytes(signingInput), Ct);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }
}
