using System.Text.Json.Nodes;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Tests.TestKit;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

namespace AutoDev.Activities.Tests.Chat;

/// <summary>Channel parity (spec Sections 11.6 and 12.1): one card model renders to Block Kit and Adaptive Card 1.5, checked against golden files.</summary>
public sealed class CardRenderingGoldenTests
{
    private static readonly SlackBlockKitRenderer Slack = new(Samples.PortalHost);
    private static readonly AdaptiveCardRenderer Teams = new(Samples.PortalHost);

    [Fact]
    public void GateCardMatchesGoldenFilesOnBothChannels()
    {
        ChatCard card = Samples.Composer().GateCard(Samples.PlanGate(Samples.SlackThread), Samples.Proposal(), []);
        Golden.AssertMatches("gate-card.slack.json", Slack.Render(card));
        Golden.AssertMatches("gate-card.teams.json", Teams.Render(card));
    }

    [Fact]
    public void CaseCardMatchesGoldenFilesOnBothChannels()
    {
        var caseCard = new CaseCard(TestStores.Tenant, TestStores.CaseId, CardTypes.Case, Samples.SlackThread, CaseStateName.Investigating,
            InvestigationMode.Bug, RiskTier.Medium, JiraKey: "TK-2291", SpentUsd: 1.25m);
        ChatCard card = Samples.Composer().CaseCard(caseCard, new BriefFields(
            "Overnight shifts end before they start. Patient [PERSON_1] was affected.", "bug", "S2", "timekeeping-api"));
        Golden.AssertMatches("case-card.slack.json", Slack.Render(card));
        Golden.AssertMatches("case-card.teams.json", Teams.Render(card));
    }

    [Fact]
    public void BothRenderingsCarryTheSameActionsAndLinks()
    {
        ChatCard card = Samples.Composer().GateCard(Samples.PlanGate(Samples.SlackThread), Samples.Proposal(), []);
        JsonObject slack = Slack.Render(card), teams = Teams.Render(card);

        var slackActions = slack["blocks"]!.AsArray().Where(b => (string?)b!["type"] == "actions").SelectMany(b => b!["elements"]!.AsArray()).Select(e => (string)e!["action_id"]!).ToList();
        var teamsSet = teams["body"]!.AsArray().Single(b => (string?)b!["type"] == "ActionSet")!["actions"]!.AsArray();
        var teamsActions = teamsSet.Where(a => (string?)a!["type"] == "Action.Execute").Select(a => (string)a!["verb"]!).ToList();
        Assert.Equal(["autodev.gate.approve.a", "autodev.gate.approve.b", "autodev.gate.requestchanges", "autodev.gate.reject"], slackActions);
        Assert.Equal(slackActions, teamsActions);
        Assert.All(teamsSet.Where(a => (string?)a!["type"] == "Action.Execute"), a => Assert.Equal("Action.Submit", (string?)a!["fallback"]!["type"]));
        Assert.Equal("1.5", (string?)teams["version"]);
        Assert.Contains(teams["body"]!.AsArray(), b => (string?)b!["type"] == "Input.Text");

        var teamsLinks = teamsSet.Where(a => (string?)a!["type"] == "Action.OpenUrl").Select(a => (string)a!["url"]!).ToList();
        Assert.Equal(card.Links.Select(l => l.Url.AbsoluteUri), teamsLinks);
        string context = slack["blocks"]!.AsArray().Last()!["elements"]![0]!["text"]!.GetValue<string>();
        Assert.All(teamsLinks, url => Assert.Contains($"<{url}|", context, StringComparison.Ordinal));
    }

    [Fact]
    public void PortalOnlyGateHasNoButtonsAndLinksToThePortal()
    {
        ChatCard card = Samples.Composer().GateCard(Samples.PlanGate(Samples.SlackThread, portalOnly: true), Samples.Proposal(), []);
        Assert.Empty(card.Actions);
        Assert.False(card.CommentInput);
        Assert.Contains(card.Links, l => l.Url.AbsolutePath.Contains("/gates/1", StringComparison.Ordinal));
    }

    // Chat buttons cannot carry an acknowledgement or a new cap, so these gates are decided in the portal (finding FUNC-1).
    public static TheoryData<string> GatesChatCannotDecide() => new() { "overlap", "quarantine", "budget" };

    private static GateSpec GateNeeding(string what)
    {
        GateSpec plan = Samples.PlanGate(Samples.SlackThread);
        return what switch
        {
            "overlap" => plan with { OverlapAcknowledgementRequired = true },
            "quarantine" => plan with { QuarantineAcknowledgementRequired = true },
            _ => plan with
            {
                Kind = GateKind.BudgetExtension,
                PlanVersion = 0,
                PlanSha256 = "",
                ScopePaths = [],
                AllowedDecisions = [DecisionKind.Approve, DecisionKind.Reject],
                Budget = new BudgetRequestInfo(11.40m, 3.10m, 5.00m, 12.00m, 12.00m),
            },
        };
    }

    [Theory]
    [MemberData(nameof(GatesChatCannotDecide))]
    public void GatesChatCannotDecideHaveNoButtonsAndLinkToThePortalGate(string what)
    {
        GateSpec spec = GateNeeding(what);
        ChatCard card = Samples.Composer().GateCard(spec, what == "budget" ? null : Samples.Proposal(), []);

        Assert.Empty(card.Actions);
        Assert.False(card.CommentInput);
        Assert.Contains(card.Links, l => l.Label == "Decide in portal" && l.Url.AbsolutePath.EndsWith("/gates/1", StringComparison.Ordinal));
        Assert.Contains(card.Lines, l => l.StartsWith("This decision is made in the portal", StringComparison.Ordinal));
        Assert.DoesNotContain("step-up", string.Join('\n', card.Lines), StringComparison.Ordinal);

        ChatCard reminder = Samples.Composer().Reminder(spec, new ReminderRung(TimeSpan.FromHours(4), false), 0);
        Assert.Contains(reminder.Links, l => l.Url.AbsolutePath.EndsWith("/gates/1", StringComparison.Ordinal));
    }

    [Fact]
    public void BudgetGateCardMatchesGoldenFilesOnBothChannels()
    {
        ChatCard card = Samples.Composer().GateCard(GateNeeding("budget"), null, []);
        Golden.AssertMatches("budget-gate-card.slack.json", Slack.Render(card));
        Golden.AssertMatches("budget-gate-card.teams.json", Teams.Render(card));
    }

    [Fact]
    public void ButtonDataBindsTheGateNonceAndDigest()
    {
        GateSpec spec = Samples.PlanGate(Samples.TeamsThread);
        CardAction approveA = Samples.Composer().GateCard(spec, Samples.Proposal(), []).Actions.First();
        Assert.Equal(new GateCardAction(spec.CaseId, $"case/{TestStores.CaseId}/gate/1", spec.PlanVersion, spec.PlanSha256, "n-0001", DecisionKind.Approve, "A"),
            approveA.Value);
    }

    [Fact]
    public void ASingleOptionPlanStillBindsItsApproveButtonToTheOption()
    {
        GateSpec spec = Samples.PlanGate(Samples.SlackThread);
        ProposalSummary single = Samples.Proposal() with { Options = [Samples.Proposal().Options[0]] };
        CardAction approve = Assert.Single(Samples.Composer().GateCard(spec, single, []).Actions, a => a.Value.Decision == DecisionKind.Approve);
        Assert.Equal("A", approve.Value.Option);
    }

    [Fact]
    public void BothChannelsCarryGateCardActionJsonThatTheEdgeParses()
    {
        // C10 cross-check: the Slack value and the Teams Action.Execute data are exactly GateCardAction.ToJson, which the
        // ingress and the approval signer parse with GateCardAction.TryParse.
        ChatCard card = Samples.Composer().GateCard(Samples.PlanGate(Samples.SlackThread), Samples.Proposal(), []);
        JsonObject slack = Slack.Render(card), teams = Teams.Render(card);
        var slackValues = slack["blocks"]!.AsArray().Where(b => (string?)b!["type"] == "actions").SelectMany(b => b!["elements"]!.AsArray())
            .Select(e => (string)e!["value"]!).ToList();
        var teamsData = teams["body"]!.AsArray().Single(b => (string?)b!["type"] == "ActionSet")!["actions"]!.AsArray()
            .Where(a => (string?)a!["type"] == "Action.Execute").Select(a => a!["data"]!.ToJsonString()).ToList();

        Assert.Equal(card.Actions.Select(a => a.Value.ToJson()), slackValues);
        foreach ((CardAction action, string json) in card.Actions.Zip(teamsData))
        {
            Assert.True(GateCardAction.TryParse(json, out GateCardAction? parsed));
            Assert.Equal(action.Value, parsed);
            Assert.StartsWith(GateCardAction.SlackActionPrefix, action.Id, StringComparison.Ordinal);
        }
        Assert.All(slackValues, v => Assert.True(GateCardAction.TryParse(v, out _)));
    }

    [Fact]
    public void SecuritySensitiveCaseCardSaysOnlyRoutedToSecurity()
    {
        var caseCard = new CaseCard(TestStores.Tenant, TestStores.CaseId, CardTypes.Case, Samples.SlackThread, CaseStateName.Triaging, SecuritySensitive: true);
        ChatCard card = Samples.Composer().CaseCard(caseCard, new BriefFields("Auth bypass in login", "bug", "S1", "auth"));
        Assert.Equal("Routed to Security.", card.Headline);
        Assert.Empty(card.Lines);
        Assert.Empty(card.Facts);
    }
}
