using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Gates;

/// <summary>
/// A delivered copy of a gate card, recorded in <c>gate.cards[]</c> (spec Section 8.5). Clicks are accepted only on
/// recorded copies, and card updates fan out to every copy.
/// </summary>
/// <param name="MessageId">The Slack <c>ts</c> or the Teams activity ID.</param>
/// <param name="RecipientOid">Set for direct-message copies.</param>
public sealed record CardCopy(ChatPlatform Platform, string Channel, string MessageId, string? RecipientOid = null);
