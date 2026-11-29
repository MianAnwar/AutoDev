using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Tests.Support;
using AutoDev.Data.Inbox;

namespace AutoDev.Contracts.Tests.Data;

/// <summary>The <c>inbox_events.routing</c> schema: IDs and kinds only, and never the actor token (migration 0002).</summary>
public sealed class InboxRoutingTests
{
    [Fact]
    public void Routing_round_trips_ids_and_the_card_and_omits_defaults()
    {
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.GateDecision, Platform = ChatPlatform.Slack, Workspace = "T024BE7LD", Channel = "C07TKBUGS",
            MessageId = "1793715700.000200", SenderId = "U0CHEN", HasComment = true,
            Card = new GateCardAction(Samples.CaseId, "case/AD-2026-004211/gate/2", 1, Samples.Sha, "nonce-1", DecisionKind.Approve),
        };

        string json = routing.ToJson();

        Assert.Equal(routing, InboxRouting.FromJson(json));
        Assert.Contains("\"kind\":\"gate.decision\"", json);
        Assert.Contains("\"planSha256\"", json);
        Assert.DoesNotContain("merged", json);
        Assert.DoesNotContain("actorToken", json);
        Assert.Equal("{\"kind\":\"chat.message\"}", new InboxRouting { Kind = InboxRoutingKinds.ChatMessage }.ToJson());
    }

    [Fact]
    public void A_token_left_in_routing_by_an_earlier_ingress_is_not_read()
    {
        InboxRouting routing = InboxRouting.FromJson("{\"kind\":\"gate.decision\",\"actorToken\":\"eyJ.fake.token\",\"signerRejection\":\"x\"}");

        Assert.Equal((InboxRoutingKinds.GateDecision, "x"), (routing.Kind, routing.SignerRejection));
        Assert.DoesNotContain("actorToken", routing.ToJson());
    }
}
