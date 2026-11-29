using System.Text.Json.Nodes;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using SlackNet;
using SlackNet.WebApi;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Slack over SlackNet 0.20.1, wrapped (spec Sections 9.1 and 11.2: single maintainer, so nothing else depends on it).
/// Messages are form posts with Block Kit from <see cref="SlackBlockKitRenderer"/>; link unfurling is off.
/// </summary>
public sealed class SlackChannel(ISlackApiClient client, SlackBlockKitRenderer renderer) : IChatChannel
{
    /// <inheritdoc />
    public ChatPlatform Platform => ChatPlatform.Slack;

    /// <inheritdoc />
    public async Task<ChatMessageRef> PostAsync(string channel, string? thread, ChatCard card, CancellationToken cancellationToken = default)
    {
        PostMessageResponse response = await CallAsync<PostMessageResponse>("chat.postMessage", Message(card, channel, thread), cancellationToken);
        return new ChatMessageRef(ChatPlatform.Slack, response.Channel ?? channel, response.Ts, thread);
    }

    /// <inheritdoc />
    public async Task<ChatMessageRef> UpdateAsync(ChatMessageRef message, ChatCard card, CancellationToken cancellationToken = default)
    {
        Dictionary<string, string> fields = Message(card, message.Channel, null);
        fields["ts"] = message.MessageId;
        MessageTsResponse response = await CallAsync<MessageTsResponse>("chat.update", fields, cancellationToken);
        return message with { MessageId = response.Ts ?? message.MessageId };
    }

    /// <inheritdoc />
    public async Task<ChatMessageRef> PostPrivateAsync(string channel, string? thread, string userId, ChatCard card, CancellationToken cancellationToken = default)
    {
        Dictionary<string, string> fields = Message(card, channel, thread);
        fields["user"] = userId;
        PostEphemeralResponse response = await CallAsync<PostEphemeralResponse>("chat.postEphemeral", fields, cancellationToken);
        return new ChatMessageRef(ChatPlatform.Slack, channel, response.MessageTs, thread);
    }

    /// <inheritdoc />
    public async Task<ChatMessageRef> PostDirectAsync(string userId, ChatCard card, CancellationToken cancellationToken = default)
    {
        string channel;
        try
        {
            channel = await client.Conversations.Open([userId], cancellationToken);
        }
        catch (SlackException e)
        {
            throw ChatErrors.FromSlack(e.ErrorCode, e);
        }
        return await PostAsync(channel, null, card, cancellationToken);
    }

    private Dictionary<string, string> Message(ChatCard card, string channel, string? thread)
    {
        JsonObject payload = renderer.Render(card);
        var fields = new Dictionary<string, string>
        {
            ["channel"] = channel,
            ["text"] = payload["text"]!.GetValue<string>(),
            ["blocks"] = payload["blocks"]!.ToJsonString(),
            ["unfurl_links"] = "false",
            ["unfurl_media"] = "false",
        };
        if (thread is not null) fields["thread_ts"] = thread;
        return fields;
    }

    private async Task<T> CallAsync<T>(string method, Dictionary<string, string> fields, CancellationToken cancellationToken) where T : class
    {
        try
        {
            // VERIFY(spec §11.2): SlackNet 0.20.1 sends form content as the body and adds the bot token header; blocks travel
            // as a JSON string, which Slack accepts for form-encoded chat.* calls.
            return await client.Post<T>(method, [], new FormUrlEncodedContent(fields), cancellationToken);
        }
        catch (SlackException e)
        {
            throw ChatErrors.FromSlack(e.ErrorCode, e);
        }
        catch (HttpRequestException e)
        {
            throw new ChatDeliveryException(ChatErrors.Transient, true, null, e);
        }
    }
}
