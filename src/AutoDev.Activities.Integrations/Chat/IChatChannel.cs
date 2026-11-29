using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// The chat port (spec Section 3.1 "<c>IChatChannel</c> port"; SlackNet sits behind it). Implementations render the
/// channel-neutral card themselves and throw <see cref="ChatDeliveryException"/> with a Section 10.6 error type.
/// </summary>
public interface IChatChannel
{
    /// <summary>The platform this channel serves.</summary>
    ChatPlatform Platform { get; }

    /// <summary>Posts into <paramref name="channel"/>, as a thread reply when <paramref name="thread"/> is set.</summary>
    Task<ChatMessageRef> PostAsync(string channel, string? thread, ChatCard card, CancellationToken cancellationToken = default);

    /// <summary>Edits a posted message in place (<c>chat.update</c>; Teams activity update).</summary>
    Task<ChatMessageRef> UpdateAsync(ChatMessageRef message, ChatCard card, CancellationToken cancellationToken = default);

    /// <summary>A notice only <paramref name="userId"/> sees (Slack ephemeral; Teams proactive 1:1).</summary>
    Task<ChatMessageRef> PostPrivateAsync(string channel, string? thread, string userId, ChatCard card, CancellationToken cancellationToken = default);

    /// <summary>A direct message (Slack <c>conversations.open</c>; Teams proactive 1:1).</summary>
    Task<ChatMessageRef> PostDirectAsync(string userId, ChatCard card, CancellationToken cancellationToken = default);
}
