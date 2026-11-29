using AutoDev.Contracts.Model;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>The registered <see cref="IChatChannel"/> per platform.</summary>
public sealed class ChatChannels(IEnumerable<IChatChannel> channels)
{
    private readonly Dictionary<ChatPlatform, IChatChannel> _byPlatform = channels.ToDictionary(c => c.Platform);

    /// <summary>The channel for <paramref name="platform"/>; a missing one is a configuration fault (<c>ChatAuth</c>).</summary>
    public IChatChannel For(ChatPlatform platform) =>
        _byPlatform.TryGetValue(platform, out IChatChannel? channel) ? channel : throw new ChatDeliveryException(Contracts.ErrorTypes.ChatAuth, false);
}
