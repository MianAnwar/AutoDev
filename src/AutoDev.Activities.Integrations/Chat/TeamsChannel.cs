using System.Text.Json;
using System.Text.Json.Nodes;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using Microsoft.Teams.Apps;
using Microsoft.Teams.Apps.Schema;
using Microsoft.Teams.Core;
using Microsoft.Teams.Core.Schema;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Teams over Microsoft.Teams.Apps 2.2.1 (spec Sections 2.4 and 11.2): proactive messages into the case's reply chain,
/// Adaptive Card 1.5 attachments with <c>Action.Execute</c>, in-place activity updates, and proactive 1:1 conversations
/// for private notices and direct messages (the app is pre-installed in personal scope).
/// </summary>
public sealed class TeamsChannel(ConversationClient client, AdaptiveCardRenderer renderer, Uri serviceUrl, string botId, string tenantId) : IChatChannel
{
    /// <inheritdoc />
    public ChatPlatform Platform => ChatPlatform.Teams;

    /// <inheritdoc />
    public async Task<ChatMessageRef> PostAsync(string channel, string? thread, ChatCard card, CancellationToken cancellationToken = default)
    {
        // A reply in a channel thread addresses "{conversationId};messageid={rootActivityId}" (the Bot Connector convention;
        // the SDK's reply-chain API is still experimental in 2.2.1).
        // VERIFY(spec §2.4): proactive thread replies with this conversation ID form on Microsoft.Teams.Core 2.2.1.
        string conversation = thread is null ? channel : $"{channel};messageid={thread}";
        SendActivityResponse? response = await CallAsync(false, () => client.SendActivityAsync(conversation, Activity(card), serviceUrl, cancellationToken: cancellationToken));
        return new ChatMessageRef(ChatPlatform.Teams, channel, response?.Id ?? throw new ChatDeliveryException(ChatErrors.Transient, true), thread);
    }

    /// <inheritdoc />
    public async Task<ChatMessageRef> UpdateAsync(ChatMessageRef message, ChatCard card, CancellationToken cancellationToken = default)
    {
        await CallAsync(true, () => client.UpdateActivityAsync(message.Channel, message.MessageId, Activity(card), serviceUrl, cancellationToken: cancellationToken));
        return message;
    }

    /// <inheritdoc />
    // VERIFY(spec §2.4): a proactive 1:1 is the private-notice form; a refresh.userIds user-specific view is the fallback.
    public Task<ChatMessageRef> PostPrivateAsync(string channel, string? thread, string userId, ChatCard card, CancellationToken cancellationToken = default) =>
        PostDirectAsync(userId, card, cancellationToken);

    /// <inheritdoc />
    public async Task<ChatMessageRef> PostDirectAsync(string userId, ChatCard card, CancellationToken cancellationToken = default)
    {
        var parameters = new ConversationParameters
        {
            IsGroup = false,
            TenantId = tenantId,
            Bot = new ChannelAccount { Id = botId },
            Members = [new ChannelAccount { Id = userId }],
        };
        CreateConversationResponse? conversation = await CallAsync(false, () => client.CreateConversationAsync(parameters, serviceUrl, cancellationToken: cancellationToken));
        return await PostAsync(conversation?.Id ?? throw new ChatDeliveryException(ChatErrors.Transient, true), null, card, cancellationToken);
    }

    private MessageActivityInput Activity(ChatCard card)
    {
        JsonObject content = renderer.Render(card);
        // VERIFY(spec §11.2): Microsoft.Teams.Apps 2.2.1 serializes TeamsAttachment.Content as given (a JsonElement here).
        var attachment = new TeamsAttachment
        {
            ContentType = AttachmentContentTypes.AdaptiveCard,
            Content = JsonSerializer.SerializeToElement(content),
        };
        return new MessageActivityInput().WithText(ChatText.Neutralize(card.Headline)).AddAttachment(attachment);
    }

    private static async Task<T> CallAsync<T>(bool addressedActivity, Func<Task<T>> call)
    {
        try
        {
            return await call();
        }
        catch (HttpRequestException e)
        {
            throw ChatErrors.FromTeams(e.StatusCode, addressedActivity, e);
        }
    }
}
