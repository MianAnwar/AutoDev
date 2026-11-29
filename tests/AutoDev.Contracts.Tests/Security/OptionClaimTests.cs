using System.Buffers.Text;
using System.Text;
using System.Text.Json.Nodes;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Security;

namespace AutoDev.Contracts.Tests.Security;

/// <summary>
/// Review fixes to <c>VerifiedActor</c> tokens: the <c>opt</c> claim binds an approval to one plan option (finding SEC-2),
/// step-up is bound to the gate's authentication context (SEC-7), and only live-confirmed roles count (SEC-3).
/// </summary>
public sealed class OptionClaimTests(SecurityFixture keys) : IClassFixture<SecurityFixture>
{
    private const string GateId = "case/AD-2026-004211/gate/2";
    private static readonly DateTimeOffset Now = SecurityFixture.Now;
    private static readonly ActorRole[] Approver = [ActorRole.PlanApprover];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_option_claim_round_trips_and_binds_the_submitted_option()
    {
        string token = await MintAsync(DecisionKind.Approve, "B");

        Assert.Contains("\"opt\":\"B\"", PayloadJson(token));
        Assert.Equal("B", VerifiedActorToken.Read(token).Option);
        Assert.True(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, "B", GateKind.PlanApproval,
            out VerifiedActor? actor, out TokenRejection none));
        Assert.Equal(("B", TokenRejection.None), (actor.Option, none));

        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, "A", GateKind.PlanApproval,
            out VerifiedActor? swapped, out TokenRejection other));
        Assert.Null(swapped);
        Assert.Equal(TokenRejection.WrongOption, other);
        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, null, GateKind.PlanApproval,
            out _, out TokenRejection missing));
        Assert.Equal(TokenRejection.WrongOption, missing);
        // Case matters: options are IDs, compared ordinally.
        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, "b", GateKind.PlanApproval, out _, out _));
        // A carried option binds on every gate kind, not only where it is required.
        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, "A", GateKind.ScopeChange, out _, out _));
        // The earlier checks still come first.
        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Reject, "B", GateKind.PlanApproval,
            out _, out TokenRejection decision));
        Assert.Equal(TokenRejection.WrongDecision, decision);
    }

    [Fact]
    public async Task A_token_without_opt_still_parses_but_cannot_approve_a_plan()
    {
        string token = await MintAsync(DecisionKind.Approve, null);

        Assert.DoesNotContain("\"opt\"", PayloadJson(token));
        Assert.Null(VerifiedActorToken.Read(token).Option);
        Assert.True(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, out _, out _));
        Assert.False(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, "A", GateKind.PlanApproval,
            out _, out TokenRejection reason));
        Assert.Equal(TokenRejection.WrongOption, reason);

        // Where no option is required, an option-less token verifies whatever the request names.
        Assert.True(VerifiedActorToken.TryVerifyDecision(token, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Approve, null, GateKind.BudgetExtension, out _, out _));
        string reject = await MintAsync(DecisionKind.Reject, null);
        Assert.True(VerifiedActorToken.TryVerifyDecision(reject, keys.Keys, Now, GateId, "nonce-1", DecisionKind.Reject, null, GateKind.PlanApproval, out _, out _));
    }

    [Fact]
    public void Only_an_approve_on_a_plan_approval_gate_requires_an_option()
    {
        foreach (GateKind kind in Enum.GetValues<GateKind>())
        {
            foreach (DecisionKind decision in Enum.GetValues<DecisionKind>())
                Assert.Equal(kind == GateKind.PlanApproval && decision == DecisionKind.Approve, VerifiedActorToken.RequiresOption(kind, decision));
        }
    }

    [Fact]
    public async Task Only_gate_decide_tokens_may_carry_a_non_blank_option()
    {
        VerifiedActor cancel = SecurityFixture.Actor("oid-chen", Approver, ActorActions.CaseCancel, "case/AD-2026-004211", null) with { Option = "A" };
        await Assert.ThrowsAsync<ArgumentException>(() => VerifiedActorToken.CreateAsync(cancel, keys.ApprovalSigner, Ct));
        VerifiedActor blank = SecurityFixture.Actor("oid-chen", Approver) with { Decision = DecisionKind.Approve, Option = " " };
        await Assert.ThrowsAsync<ArgumentException>(() => VerifiedActorToken.CreateAsync(blank, keys.ApprovalSigner, Ct));

        // Correctly signed tokens that smuggle opt into another action, or carry a blank opt, are malformed.
        string plain = await VerifiedActorToken.CreateAsync(cancel with { Option = null }, keys.ApprovalSigner, Ct);
        Assert.Equal(TokenRejection.Malformed, Rejection(await WithClaimAsync(plain, "opt", "A")));
        string decide = await MintAsync(DecisionKind.Approve, "A");
        Assert.Equal(TokenRejection.Malformed, Rejection(await WithClaimAsync(decide, "opt", "")));
    }

    [Fact]
    public void Step_up_must_satisfy_the_required_authentication_context()
    {
        VerifiedActor recent = SecurityFixture.Actor("oid-kim", [ActorRole.EngineeringManager], authTime: Now.AddMinutes(-4)) with { AuthContexts = ["c1", "c3"] };
        TimeSpan window = TimeSpan.FromMinutes(10);

        Assert.True(recent.HasStepUpWithin(window, Now, "c1"));
        Assert.True(recent.HasStepUpWithin(window, Now, "c3"));
        Assert.False(recent.HasStepUpWithin(window, Now, "c2"));
        Assert.False(recent.HasStepUpWithin(window, Now, "C1"));
        Assert.False(recent.HasStepUpWithin(window, Now, ""));
        Assert.True(recent.HasStepUpWithin(window, Now, null));
        Assert.Equal(recent.HasStepUpWithin(window, Now), recent.HasStepUpWithin(window, Now, null));
        Assert.False((recent with { AuthTime = Now.AddMinutes(-11) }).HasStepUpWithin(window, Now, "c1"));
        Assert.False((recent with { AuthMethods = ["pwd"] }).HasStepUpWithin(window, Now, "c1"));
        Assert.False((recent with { AuthContexts = [] }).HasStepUpWithin(window, Now, null));
    }

    [Fact]
    public void Effective_roles_are_snapshot_roles_confirmed_live_with_contextual_roles_exempt()
    {
        VerifiedActor actor = SecurityFixture.Actor("oid-alvarez", [ActorRole.PlanApprover, ActorRole.Director]);

        Assert.Equal([ActorRole.PlanApprover, ActorRole.CaseOwner],
            actor.EffectiveRoles([ActorRole.PlanApprover, ActorRole.TechLead, ActorRole.CaseOwner, ActorRole.PlanApprover]));
        Assert.Equal([ActorRole.Requester], (actor with { Roles = [] }).EffectiveRoles([ActorRole.Requester, ActorRole.EngineeringManager]));
        Assert.Empty(actor.EffectiveRoles([]));
        Assert.Equal([ActorRole.Requester, ActorRole.CaseOwner], Enum.GetValues<ActorRole>().Where(r => r.IsContextual()));
    }

    private Task<string> MintAsync(DecisionKind decision, string? option) =>
        VerifiedActorToken.CreateAsync(SecurityFixture.Actor("oid-chen", Approver) with { Decision = decision, Option = option }, keys.ApprovalSigner, Ct);

    private TokenRejection Rejection(string token)
    {
        Assert.False(VerifiedActorToken.TryVerify(token, keys.Keys, Now, out _, out TokenRejection rejection));
        return rejection;
    }

    private static string PayloadJson(string token) => Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token.Split('.')[1]));

    private async Task<string> WithClaimAsync(string token, string claim, string value)
    {
        JsonObject payload = JsonNode.Parse(PayloadJson(token))!.AsObject();
        payload[claim] = value;
        string signingInput = token.Split('.')[0] + "." + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload.ToJsonString()));
        byte[] signature = await keys.ApprovalSigner.SignAsync(Encoding.ASCII.GetBytes(signingInput), Ct);
        return signingInput + "." + Base64Url.EncodeToString(signature);
    }
}
