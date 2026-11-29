using AutoDev.Contracts.Gates;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>Button emphasis; there is never a default button (spec Section 8.4).</summary>
public enum CardActionStyle
{
    Default,
    Primary,
    Danger,
}

/// <summary>A gate card button: Slack <c>action_id</c> plus value, Teams <c>Action.Execute</c> verb plus data.</summary>
/// <param name="Id">The Slack <c>action_id</c> and Teams verb; starts with <see cref="GateCardAction.SlackActionPrefix"/>.</param>
/// <param name="Value">The binding the signer verifies (Section 8.5), sent as <see cref="GateCardAction.ToJson"/> on both channels.</param>
public sealed record CardAction(string Id, string Label, CardActionStyle Style, GateCardAction Value);

/// <summary>A label and value pair (allowlisted fields only).</summary>
public sealed record CardFact(string Label, string Value);

/// <summary>A link built by code from the portal-host allowlist (Section 9.1); never from model text.</summary>
public sealed record CardLink(string Label, Uri Url);

/// <summary>
/// The channel-neutral card (spec Sections 2.4, 8.4 and 12.1): one model rendered to Slack Block Kit and to Adaptive
/// Card 1.5. Every string is treated as untrusted and escaped per channel by the renderer.
/// </summary>
/// <param name="Lines">Body paragraphs (summaries may contain model text).</param>
/// <param name="CommentInput">Teams shows an <c>Input.Text</c> for request-changes comments; Slack opens a modal from ingress.</param>
/// <param name="Footer">"AutoDev (AI) | Case ... | AI-generated." (Section 8.6).</param>
public sealed record ChatCard(
    string Headline,
    IReadOnlyList<string> Lines,
    IReadOnlyList<CardFact> Facts,
    IReadOnlyList<CardAction> Actions,
    IReadOnlyList<CardLink> Links,
    string Footer,
    bool CommentInput = false)
{
    /// <summary>Every text the card shows, for outbound DLP (Section 6.4).</summary>
    public string AllText() => string.Join('\n',
        new[] { Headline, Footer }.Concat(Lines).Concat(Facts.SelectMany(f => new[] { f.Label, f.Value })).Concat(Actions.Select(a => a.Label)));
}
