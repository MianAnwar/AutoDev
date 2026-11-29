using System.Text.Json.Nodes;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Tests.TestKit;

namespace AutoDev.Activities.Tests.Chat;

/// <summary>Escaping and neutralization of model text (spec Section 9.1, "Unsafe rendering of model text").</summary>
public sealed class ChatTextTests
{
    [Theory]
    [InlineData("<!channel> deploy now", " deploy now")]
    [InlineData("ping <@U024BE7LH> please", "ping  please")]
    [InlineData("see <#C024BE7LR|general>", "see ")]
    [InlineData("open <https://evil.example/x|docs>", "open ")]
    [InlineData("mail <mailto:a@b.example|a>", "mail ")]
    public void SlackMarkupIsRemoved(string input, string expected) => Assert.Equal(expected, ChatText.Neutralize(input));

    [Theory]
    [InlineData("@here look", "＠here look")]
    [InlineData("hey @channel", "hey ＠channel")]
    [InlineData("@Everyone", "＠Everyone")]
    public void BroadcastMentionsAreBroken(string input, string expected) => Assert.Equal(expected, ChatText.Neutralize(input));

    [Fact]
    public void BareUrlsAreDefanged()
    {
        string text = ChatText.Neutralize("download https://evil.example/payload and ftp://x.example");
        Assert.DoesNotContain("://", text, StringComparison.Ordinal);
        Assert.Contains("https[:]//evil.example/payload", text, StringComparison.Ordinal);
    }

    [Fact]
    public void BidiAndInvisibleCharactersAreStripped() =>
        Assert.Equal("abcdef", ChatText.Neutralize("ab‮cd​ef﻿"));

    [Fact]
    public void SlackMrkdwnEscapesAngleBracketsAndAmpersands() =>
        Assert.Equal("a &lt;b&gt; &amp; c", ChatText.SlackMrkdwn("a <b> & c"));

    [Fact]
    public void TeamsTextHasNoMarkdownLinksOrMentions()
    {
        string text = ChatText.Teams("[click](https://evil.example) <at>Bob</at> **bold** <img src=x>");
        Assert.DoesNotContain("](", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<at>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", text, StringComparison.Ordinal);
        Assert.Contains("\\[click\\]", text, StringComparison.Ordinal);
        Assert.Contains("\\*\\*bold\\*\\*", text, StringComparison.Ordinal);
    }

    [Fact]
    public void SlackModelTextOnlyAppearsInPlainTextObjects()
    {
        ChatCard card = Samples.Composer().GateCard(Samples.PlanGate(Samples.SlackThread), Samples.Proposal(), []);
        JsonObject rendered = new SlackBlockKitRenderer(Samples.PortalHost).Render(card);
        var lines = rendered["blocks"]!.AsArray().Where(b => (string?)b!["type"] == "section" && b["text"] is not null).Skip(1).Select(b => b!["text"]!).ToList();
        Assert.All(lines, t => Assert.Equal("plain_text", (string?)t["type"]));
        string json = rendered.ToJsonString();
        Assert.DoesNotContain("<!channel>", json, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.example|", json, StringComparison.Ordinal);
        Assert.DoesNotContain("https://evil", json, StringComparison.Ordinal);
    }

    [Fact]
    public void LinksOutsideThePortalHostAreRefused()
    {
        var card = new ChatCard("x", [], [], [], [new CardLink("bad", new Uri("https://evil.example/"))], "f");
        Assert.Throws<InvalidOperationException>(() => new SlackBlockKitRenderer(Samples.PortalHost).Render(card));
        Assert.Throws<InvalidOperationException>(() => new AdaptiveCardRenderer(Samples.PortalHost).Render(card));
    }

    [Fact]
    public void SentencesWithPhiTokensAreDropped() =>
        Assert.Equal("Shifts end early. Fix the window.",
            CardComposer.DropSentencesWithPhiTokens("Shifts end early. Patient [PERSON_1] in [PHI masked: room] saw it. Fix the window."));
}
