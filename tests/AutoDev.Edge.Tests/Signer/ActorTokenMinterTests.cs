using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoDev.ApprovalSigner.Minting;
using AutoDev.Contracts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;
using AutoDev.Data.Ledger;
using AutoDev.Edge.Security.Identity;
using AutoDev.Edge.Security.Signer;
using AutoDev.Edge.Security.Verification;
using AutoDev.Edge.Tests.TestSupport;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoDev.Edge.Tests.Signer;

/// <summary>
/// The approval signer mints and the workflow validators verify (spec Sections 4.6 and 8.5): round trips, plus forged,
/// expired, wrong-purpose and wrong-binding tokens.
/// </summary>
public sealed class ActorTokenMinterTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);
    private static readonly byte[] DevKey = RandomNumberGenerator.GetBytes(32);
    private const string PortalClientId = "autodev-portal-test";

    private readonly FakeTimeProvider _time = new(Now);
    private readonly EcdsaTokenSigner _signer = EcdsaTokenSigner.Generate("signer-test", KeyPurpose.ActorToken);
    private readonly InMemoryLedgerStore _ledger = new();
    private readonly TestBotFramework _bot = new();
    private readonly ActorTokenMinter _minter;

    public ActorTokenMinterTests()
    {
        var directory = new InMemoryActorDirectory(new DirectoryOptions
        {
            LocalSlackUsers = { [$"{TestSlack.TeamId}:{TestSlack.UserId}"] = TestSlack.ApproverOid },
            LocalRoles = { [TestSlack.ApproverOid] = [nameof(ActorRole.PlanApprover), nameof(ActorRole.AiPlatformOwner)] },
        });
        var portalOptions = new PortalIdentityOptions { ClientId = PortalClientId, LocalDevSigningKey = Convert.ToBase64String(DevKey) };
        var signerOptions = new SignerOptions { Tenant = "ssi-core" };
        _minter = new ActorTokenMinter(_signer,
            new ChatClickVerifier(TestSlack.Options(), TestBotFramework.Options(), new BotFrameworkTokenValidator(_bot.Metadata, TestBotFramework.Options(), _time), _time),
            new PortalTokenValidator(new LocalDevPortalTokenKeys(DevKey), portalOptions, _time),
            directory, _ledger, new RejectionTracker(signerOptions), signerOptions, portalOptions, _time, NullLogger<ActorTokenMinter>.Instance);
    }

    private TrustedKeys Keys => new([_signer.ToTrustedKey(Now.AddHours(-1), Now.AddDays(1))]);

    private Task<MintResponse> MintSlackAsync(byte[] body, Dictionary<string, string>? headers = null) =>
        _minter.MintForChatAsync(new ChatMintRequest(IdentitySource.Slack, Convert.ToBase64String(body), headers ?? TestSlack.Headers(body, Now)));

    [Fact]
    public async Task A_verified_slack_click_round_trips_to_a_bound_token()
    {
        byte[] body = TestSlack.BlockAction(TestSlack.Card);
        MintResponse mint = await MintSlackAsync(body);

        Assert.NotNull(mint.Token);
        VerifiedActor? actor = VerifiedActorToken.VerifyBound(mint.Token, Keys, Now.AddMinutes(1), ActorActions.GateDecide, TestSlack.Card.GateId, TestSlack.Card.Nonce);
        Assert.NotNull(actor);
        Assert.Equal(TestSlack.ApproverOid, actor.EntraOid);
        Assert.Contains(ActorRole.PlanApprover, actor.Roles);
        Assert.Equal(IdentitySource.Slack, actor.Source);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(body)), actor.RequestSha256);
        Assert.Equal(TestSlack.Channel, actor.CardChannel);
        Assert.Equal(TestSlack.CardTs, actor.CardMessageId);
        Assert.Equal(TestSlack.Card, mint.Card);
        Assert.Equal(TestSlack.CardTs, mint.CardCopy!.MessageId);
        Assert.True(actor.ExpiresAt - actor.IssuedAt <= TimeSpan.FromMinutes(5));
        Assert.Equal(TestSlack.Card.Decision, actor.Decision);

        IReadOnlyList<LedgerEntry> ledger = await _ledger.ReadCaseAsync("ssi-core", TestSlack.Card.CaseId, TestContext.Current.CancellationToken);
        Assert.Contains(ledger, e => e.Action == "actor_token.minted" && e.ActorId == TestSlack.ApproverOid);
    }

    [Fact]
    public async Task A_forged_slack_signature_is_refused_and_ledgered()
    {
        byte[] body = TestSlack.BlockAction(TestSlack.Card);
        MintResponse mint = await MintSlackAsync(body, TestSlack.Headers(body, Now, secret: "attacker-secret"));

        Assert.Null(mint.Token);
        Assert.Equal(MintRejections.BadSignature, mint.Rejection);
        IReadOnlyList<LedgerEntry> ledger = await _ledger.ReadAsync("ssi-core", 1, 100, TestContext.Current.CancellationToken);
        Assert.Contains(ledger, e => e.Action == "actor_token.rejected.bad_signature");
    }

    [Fact]
    public async Task A_stale_click_is_refused() =>
        Assert.Equal(MintRejections.BadSignature,
            (await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card), TestSlack.Headers(TestSlack.BlockAction(TestSlack.Card), Now.AddMinutes(-6)))).Rejection);

    [Fact]
    public async Task A_click_from_a_workspace_that_is_not_allowlisted_is_refused() =>
        Assert.Equal(MintRejections.NotAllowlisted, (await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card, team: "T0OTHER"))).Rejection);

    [Fact]
    public async Task An_unknown_clicker_is_refused() =>
        Assert.Equal(MintRejections.IdentityRejected, (await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card, user: "U0STRANGER"))).Rejection);

    [Fact]
    public async Task A_token_signed_by_another_key_with_the_same_kid_does_not_verify()
    {
        using EcdsaTokenSigner forger = EcdsaTokenSigner.Generate("signer-test", KeyPurpose.ActorToken);
        var forged = new VerifiedActor(TestSlack.ApproverOid, [ActorRole.Director], ActorActions.GateDecide, TestSlack.Card.GateId, TestSlack.Card.Nonce,
            new string('0', 64), IdentitySource.Portal, Now, Now.AddMinutes(5), null, [], [], forger.KeyId, "tok_forged");
        string token = await VerifiedActorToken.CreateAsync(forged, forger, TestContext.Current.CancellationToken);

        Assert.False(VerifiedActorToken.TryVerify(token, Keys, Now, out _, out TokenRejection rejection));
        Assert.Equal(TokenRejection.BadSignature, rejection);
    }

    [Fact]
    public async Task An_expired_token_is_rejected()
    {
        MintResponse mint = await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card));
        Assert.False(VerifiedActorToken.TryVerify(mint.Token, Keys, Now.AddMinutes(6), out _, out TokenRejection rejection));
        Assert.Equal(TokenRejection.Expired, rejection);
    }

    [Fact]
    public async Task A_key_published_for_another_purpose_does_not_verify_actor_tokens()
    {
        MintResponse mint = await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card));
        TrustedKey key = _signer.ToTrustedKey(Now.AddHours(-1), Now.AddDays(1)) with { Purpose = KeyPurpose.SignalEnvelope };

        Assert.False(VerifiedActorToken.TryVerify(mint.Token, new TrustedKeys([key]), Now, out _, out TokenRejection rejection));
        Assert.Equal(TokenRejection.WrongPurpose, rejection);
    }

    [Fact]
    public async Task An_envelope_key_cannot_mint_actor_tokens()
    {
        using EcdsaTokenSigner dispatcherKey = EcdsaTokenSigner.Generate("dispatcher", KeyPurpose.SignalEnvelope);
        var actor = new VerifiedActor(TestSlack.ApproverOid, [], ActorActions.GateDecide, TestSlack.Card.GateId, null, new string('0', 64),
            IdentitySource.Slack, Now, Now.AddMinutes(5), null, [], [], dispatcherKey.KeyId, "tok_x");
        await Assert.ThrowsAsync<ArgumentException>(() => VerifiedActorToken.CreateAsync(actor, dispatcherKey, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_token_is_bound_to_its_action_subject_and_nonce()
    {
        string token = (await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card))).Token!;
        Assert.False(VerifiedActorToken.TryVerifyBound(token, Keys, Now, ActorActions.CaseCancel, TestSlack.Card.GateId, null, out _, out TokenRejection a));
        Assert.Equal(TokenRejection.WrongAction, a);
        Assert.False(VerifiedActorToken.TryVerifyBound(token, Keys, Now, ActorActions.GateDecide, "case/AD-2026-000042/gate/2", null, out _, out TokenRejection s));
        Assert.Equal(TokenRejection.WrongSubject, s);
        Assert.False(VerifiedActorToken.TryVerifyBound(token, Keys, Now, ActorActions.GateDecide, TestSlack.Card.GateId, "other-nonce", out _, out TokenRejection n));
        Assert.Equal(TokenRejection.WrongNonce, n);
    }

    [Fact]
    public async Task A_teams_action_execute_round_trips()
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "invoke",
            name = "adaptiveCard/action",
            id = "act-1",
            serviceUrl = TestBotFramework.ServiceUrl,
            channelId = "msteams",
            from = new { id = "29:user", aadObjectId = TestSlack.ApproverOid },
            recipient = new { id = "28:bot" },
            conversation = new { id = "19:abc@thread.tacv2;messageid=1700000000000" },
            channelData = new { tenant = new { id = TestBotFramework.TenantId } },
            replyToId = "1700000000123",
            value = new { action = new { type = "Action.Execute", data = TestSlack.Card } },
        });
        var headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + _bot.CreateToken(Now) };
        MintResponse mint = await _minter.MintForChatAsync(new ChatMintRequest(IdentitySource.Teams, Convert.ToBase64String(body), headers), TestContext.Current.CancellationToken);

        Assert.NotNull(mint.Token);
        VerifiedActor actor = VerifiedActorToken.VerifyBound(mint.Token, Keys, Now, ActorActions.GateDecide, TestSlack.Card.GateId, TestSlack.Card.Nonce)!;
        Assert.Equal(IdentitySource.Teams, actor.Source);
        Assert.Equal("19:abc@thread.tacv2", actor.CardChannel);
        Assert.Equal("1700000000123", actor.CardMessageId);
    }

    [Fact]
    public async Task A_chat_click_token_authorizes_only_the_clicked_decision()
    {
        MintResponse mint = await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card));

        Assert.True(VerifiedActorToken.TryVerifyDecision(mint.Token, Keys, Now, TestSlack.Card.GateId, TestSlack.Card.Nonce, TestSlack.Card.Decision,
            out _, out _));
        Assert.False(VerifiedActorToken.TryVerifyDecision(mint.Token, Keys, Now, TestSlack.Card.GateId, TestSlack.Card.Nonce, DecisionKind.Reject,
            out _, out TokenRejection rejection));
        Assert.Equal(TokenRejection.WrongDecision, rejection);
    }

    [Fact]
    public async Task A_portal_decision_with_step_up_carries_the_sign_in_facts_and_the_decision()
    {
        string idToken = DevIdToken(authTime: Now.AddMinutes(-2), contexts: ["c1"]);
        MintResponse mint = await _minter.MintForPortalAsync(new PortalMintRequest(idToken, ActorActions.GateDecide, TestSlack.Card.GateId, "nonce-1", true,
            DecisionKind.RequestChanges), TestContext.Current.CancellationToken);

        VerifiedActor actor = VerifiedActorToken.VerifyBound(mint.Token, Keys, Now, ActorActions.GateDecide, TestSlack.Card.GateId, "nonce-1")!;
        Assert.Equal(IdentitySource.Portal, actor.Source);
        Assert.True(actor.HasStepUpWithin(TimeSpan.FromMinutes(10), Now));
        Assert.Equal(DecisionKind.RequestChanges, actor.Decision);
        Assert.True(VerifiedActorToken.TryVerifyDecision(mint.Token, Keys, Now, TestSlack.Card.GateId, "nonce-1", DecisionKind.RequestChanges, out _, out _));
    }

    [Theory]
    [InlineData(ActorActions.GateDecide, null)]
    [InlineData(ActorActions.CaseRerun, DecisionKind.Approve)]
    public async Task A_portal_decision_without_dec_or_a_dec_on_another_action_is_refused(string action, DecisionKind? decision)
    {
        string subject = action == ActorActions.GateDecide ? TestSlack.Card.GateId : "case/" + TestSlack.Card.CaseId;
        MintResponse mint = await _minter.MintForPortalAsync(new PortalMintRequest(DevIdToken(Now, ["c1"]), action, subject, "nonce-1", false, decision),
            TestContext.Current.CancellationToken);

        Assert.Null(mint.Token);
        Assert.Equal(MintRejections.BadDecision, mint.Rejection);
    }

    [Theory]
    [InlineData(2, false)] // no Conditional Access context
    [InlineData(15, true)] // sign-in older than 10 minutes
    public async Task Resume_without_a_fresh_step_up_is_refused(int minutesAgo, bool withContext)
    {
        string idToken = DevIdToken(authTime: Now.AddMinutes(-minutesAgo), contexts: withContext ? ["c1"] : []);
        MintResponse mint = await _minter.MintForPortalAsync(new PortalMintRequest(idToken, ActorActions.CaseResume, "pause_1", null, false), TestContext.Current.CancellationToken);
        Assert.Equal(MintRejections.StepUpRequired, mint.Rejection);
    }

    [Fact]
    public async Task A_portal_token_signed_with_another_key_is_refused()
    {
        string forged = LocalDevIdTokens.Create(RandomNumberGenerator.GetBytes(32), PortalClientId, TestSlack.ApproverOid, Now, Now, ["mfa"], ["c1"],
            TimeSpan.FromMinutes(10));
        MintResponse mint = await _minter.MintForPortalAsync(new PortalMintRequest(forged, ActorActions.GateDecide, TestSlack.Card.GateId, "nonce-1", false,
            DecisionKind.Approve), TestContext.Current.CancellationToken);
        Assert.Equal(MintRejections.BadSignature, mint.Rejection);
    }

    [Fact]
    public async Task An_unknown_action_is_refused() =>
        Assert.Equal(MintRejections.UnknownAction,
            (await _minter.MintForPortalAsync(new PortalMintRequest(DevIdToken(Now, ["c1"]), "gate.merge", TestSlack.Card.GateId, null, false), TestContext.Current.CancellationToken)).Rejection);

    [Fact]
    public async Task A_chat_approve_click_mints_the_card_option_so_it_counts_only_for_that_option()
    {
        MintResponse mint = await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card));

        Assert.Equal("A", VerifiedActorToken.Read(mint.Token!).Option);
        Assert.True(VerifiedActorToken.TryVerifyDecision(mint.Token, Keys, Now, TestSlack.Card.GateId, TestSlack.Card.Nonce, DecisionKind.Approve, "A",
            GateKind.PlanApproval, out _, out _));
        Assert.False(VerifiedActorToken.TryVerifyDecision(mint.Token, Keys, Now, TestSlack.Card.GateId, TestSlack.Card.Nonce, DecisionKind.Approve, "B",
            GateKind.PlanApproval, out _, out TokenRejection rejection));
        Assert.Equal(TokenRejection.WrongOption, rejection);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("A;B")]
    [InlineData("AAAAAAAAAAAAAAAAA")]
    public async Task A_chat_click_with_a_malformed_option_is_refused(string option)
    {
        MintResponse mint = await MintSlackAsync(TestSlack.BlockAction(TestSlack.Card with { Option = option }));

        Assert.Null(mint.Token);
        Assert.Equal(MintRejections.BadOption, mint.Rejection);
    }

    [Fact]
    public async Task A_portal_approve_mints_the_form_option()
    {
        MintResponse mint = await _minter.MintForPortalAsync(new PortalMintRequest(DevIdToken(Now, ["c1"]), ActorActions.GateDecide, TestSlack.Card.GateId,
            "nonce-1", false, DecisionKind.Approve, Option: "B"), TestContext.Current.CancellationToken);

        Assert.Equal("B", VerifiedActorToken.Read(mint.Token!).Option);
        Assert.True(VerifiedActorToken.TryVerifyDecision(mint.Token, Keys, Now, TestSlack.Card.GateId, "nonce-1", DecisionKind.Approve, "B",
            GateKind.PlanApproval, out _, out _));
    }

    [Theory]
    [InlineData(ActorActions.CaseRerun, null, "A")]
    [InlineData(ActorActions.GateDecide, DecisionKind.Approve, "")]
    [InlineData(ActorActions.GateDecide, DecisionKind.Approve, "A B")]
    public async Task A_portal_option_on_another_action_or_a_malformed_option_is_refused(string action, DecisionKind? decision, string option)
    {
        string subject = action == ActorActions.GateDecide ? TestSlack.Card.GateId : "case/" + TestSlack.Card.CaseId;
        MintResponse mint = await _minter.MintForPortalAsync(new PortalMintRequest(DevIdToken(Now, ["c1"]), action, subject, "nonce-1", false, decision,
            option), TestContext.Current.CancellationToken);

        Assert.Null(mint.Token);
        Assert.Equal(MintRejections.BadOption, mint.Rejection);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // naming a required context implies step-up
    public async Task A_portal_step_up_must_satisfy_the_gates_required_auth_context(bool requireStepUp)
    {
        MintResponse wrongContext = await _minter.MintForPortalAsync(new PortalMintRequest(DevIdToken(Now.AddMinutes(-1), ["c1"]), ActorActions.GateDecide,
            TestSlack.Card.GateId, "nonce-1", requireStepUp, DecisionKind.Reject, RequiredAuthContext: "c2"), TestContext.Current.CancellationToken);
        Assert.Equal(MintRejections.StepUpRequired, wrongContext.Rejection);

        MintResponse rightContext = await _minter.MintForPortalAsync(new PortalMintRequest(DevIdToken(Now.AddMinutes(-1), ["c1", "c2"]), ActorActions.GateDecide,
            TestSlack.Card.GateId, "nonce-1", requireStepUp, DecisionKind.Reject, RequiredAuthContext: "c2"), TestContext.Current.CancellationToken);
        VerifiedActor actor = VerifiedActorToken.Read(rightContext.Token!);
        Assert.True(actor.HasStepUpWithin(TimeSpan.FromMinutes(10), Now, "c2"));
    }

    [Fact]
    public async Task A_blank_required_auth_context_fails_closed() =>
        Assert.Equal(MintRejections.StepUpRequired, (await _minter.MintForPortalAsync(new PortalMintRequest(DevIdToken(Now, ["c1"]), ActorActions.GateDecide,
            TestSlack.Card.GateId, "nonce-1", true, DecisionKind.Reject, RequiredAuthContext: " "), TestContext.Current.CancellationToken)).Rejection);

    [Theory]
    [InlineData("acct", "1")]
    [InlineData("upn", "someone_partner.example#EXT#@ssi.onmicrosoft.com")]
    public async Task A_guest_portal_id_token_is_refused(string claim, string value)
    {
        string idToken = LocalDevIdTokens.Create(DevKey, PortalClientId, TestSlack.ApproverOid, Now, Now, ["mfa"], ["c1"], TimeSpan.FromMinutes(10),
            new Dictionary<string, object> { [claim] = value });
        MintResponse mint = await _minter.MintForPortalAsync(new PortalMintRequest(idToken, ActorActions.GateDecide, TestSlack.Card.GateId, "nonce-1", false,
            DecisionKind.Reject), TestContext.Current.CancellationToken);

        Assert.Null(mint.Token);
        Assert.Equal(MintRejections.IdentityRejected, mint.Rejection);
    }

    [Fact]
    public void Five_rejections_in_the_window_raise_the_alert_once()
    {
        var tracker = new RejectionTracker(new SignerOptions());
        int[] counts = Enumerable.Range(0, 6).Select(i => tracker.Record("oid-1", Now.AddMinutes(i))).ToArray();
        Assert.Equal([false, false, false, false, true, false], counts.Select(tracker.IsAlert).ToArray());
        Assert.Equal(1, tracker.Record("oid-1", Now.AddMinutes(30)));
    }

    private static string DevIdToken(DateTimeOffset authTime, string[] contexts) =>
        LocalDevIdTokens.Create(DevKey, PortalClientId, TestSlack.ApproverOid, Now, authTime, ["pwd", "mfa"], contexts, TimeSpan.FromMinutes(10));

    public void Dispose()
    {
        _signer.Dispose();
        _bot.Dispose();
    }
}
