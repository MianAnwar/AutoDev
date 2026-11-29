using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Model;
using AutoDev.Data.Inbox;
using AutoDev.Edge.Security.Inbox;

namespace AutoDev.Ingress.Dev;

/// <summary>A synthetic chat message for Local mode (<c>POST /dev/messages</c>).</summary>
/// <param name="Text">The message text; it goes to the raw store like a real message and is never logged.</param>
/// <param name="Thread">Reply into an existing thread; a new thread when null.</param>
public sealed record DevMessage(string Text, string? User = null, string? Channel = null, string? Thread = null, string? EventId = null);

/// <summary>
/// Local mode only: injects a message as if a Slack user had mentioned @AutoDev in workspace <see cref="Workspace"/>. It is
/// mapped only when <c>AutoDev:Mode=Local</c>, so it never exists in Production.
/// </summary>
public static class DevMessagesEndpoint
{
    /// <summary>The synthetic Slack workspace.</summary>
    public const string Workspace = "TLOCAL";

    private const string Source = "slack";

    /// <summary>Persists the message and returns its inbox key and thread key.</summary>
    public static async Task<IResult> HandleAsync(HttpContext http, IngressPipeline pipeline, TimeProvider time, CancellationToken ct)
    {
        byte[]? body = await Http.RawBody.ReadAsync(http.Request, pipeline.Options.DevMaxBytes, ct);
        if (body is null) return pipeline.Reject("dev", "too_large", StatusCodes.Status413PayloadTooLarge);
        DevMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<DevMessage>(body, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            message = null;
        }
        if (message is null || string.IsNullOrWhiteSpace(message.Text)) return pipeline.Reject("dev", "malformed", StatusCodes.Status400BadRequest);

        string ts = (time.GetUtcNow().ToUnixTimeMilliseconds() / 1000.0).ToString("F6", System.Globalization.CultureInfo.InvariantCulture);
        string eventId = message.EventId ?? "Ev" + Guid.NewGuid().ToString("N");
        var routing = new InboxRouting
        {
            Kind = InboxRoutingKinds.ChatMessage,
            Platform = ChatPlatform.Slack,
            Workspace = Workspace,
            Channel = message.Channel ?? "CLOCAL",
            Thread = message.Thread ?? ts,
            MessageId = ts,
            SenderId = message.User ?? "ULOCAL",
            Command = ChatCommands.Parse(message.Text),
        };
        string key = IdempotencyKeys.SlackEvent(Workspace, eventId);
        var channel = new ChannelRef(ChatPlatform.Slack, Workspace, routing.Channel, routing.Thread);
        return await pipeline.PersistAsync(new InboxSubmission(pipeline.Tenant, key, Source, body, "application/json", routing),
            Results.Accepted(value: new { key, threadKey = channel.ThreadKey() }), ct);
    }
}
