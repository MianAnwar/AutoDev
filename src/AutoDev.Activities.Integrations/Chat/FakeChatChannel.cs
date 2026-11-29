using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>One recorded chat write of <see cref="FakeChatChannel"/>.</summary>
/// <param name="Operation"><c>post</c>, <c>update</c>, <c>private</c> or <c>direct</c>.</param>
/// <param name="Rendered">The Block Kit or Adaptive Card JSON that would have been sent.</param>
public sealed record FakeChatPost(string Operation, ChatPlatform Platform, string Channel, string? Thread, string? UserId, string MessageId, ChatCard Card, JsonObject Rendered);

/// <summary>
/// A chat channel for Local mode and tests (spec Section 11.6): renders exactly like the real channel and records every
/// write. <see cref="FailNext"/> injects a delivery failure.
/// </summary>
public sealed class FakeChatChannel(ChatPlatform platform, string allowedLinkHost) : IChatChannel
{
    private readonly ConcurrentQueue<FakeChatPost> _posts = new();
    private readonly ConcurrentQueue<ChatDeliveryException> _failures = new();
    private readonly HashSet<string> _deleted = [];
    private int _next;

    /// <inheritdoc />
    public ChatPlatform Platform => platform;

    /// <summary>Every write so far, in order.</summary>
    public IReadOnlyList<FakeChatPost> Posts => [.. _posts];

    /// <summary>The next call throws <paramref name="failure"/>.</summary>
    public void FailNext(ChatDeliveryException failure) => _failures.Enqueue(failure);

    /// <summary>Simulates a user deleting the message: later updates fail with <c>MessageNotFound</c>.</summary>
    public void Delete(string messageId)
    {
        lock (_deleted) _deleted.Add(messageId);
    }

    /// <inheritdoc />
    public Task<ChatMessageRef> PostAsync(string channel, string? thread, ChatCard card, CancellationToken cancellationToken = default) =>
        Record("post", channel, thread, null, card, null);

    /// <inheritdoc />
    public Task<ChatMessageRef> UpdateAsync(ChatMessageRef message, ChatCard card, CancellationToken cancellationToken = default)
    {
        lock (_deleted)
        {
            if (_deleted.Contains(message.MessageId)) throw new ChatDeliveryException(Contracts.ErrorTypes.MessageNotFound, false);
        }
        return Record("update", message.Channel, message.ThreadId, null, card, message.MessageId);
    }

    /// <inheritdoc />
    public Task<ChatMessageRef> PostPrivateAsync(string channel, string? thread, string userId, ChatCard card, CancellationToken cancellationToken = default) =>
        Record("private", channel, thread, userId, card, null);

    /// <inheritdoc />
    public Task<ChatMessageRef> PostDirectAsync(string userId, ChatCard card, CancellationToken cancellationToken = default) =>
        Record("direct", $"D-{userId}", null, userId, card, null);

    private Task<ChatMessageRef> Record(string operation, string channel, string? thread, string? userId, ChatCard card, string? messageId)
    {
        if (_failures.TryDequeue(out ChatDeliveryException? failure)) throw failure;
        string id = messageId ?? $"{(platform == ChatPlatform.Slack ? "1700000000" : "17")}.{Interlocked.Increment(ref _next):D6}";
        JsonObject rendered = platform == ChatPlatform.Slack ? new SlackBlockKitRenderer(allowedLinkHost).Render(card) : new AdaptiveCardRenderer(allowedLinkHost).Render(card);
        _posts.Enqueue(new FakeChatPost(operation, platform, channel, thread, userId, id, card, rendered));
        return Task.FromResult(new ChatMessageRef(platform, channel, id, thread));
    }
}
