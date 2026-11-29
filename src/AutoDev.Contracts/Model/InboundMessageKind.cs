using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>What an inbound chat message is to the case.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InboundMessageKind>))]
public enum InboundMessageKind
{
    /// <summary>The message that opened the case (update-with-start).</summary>
    FirstMessage,
    /// <summary>A thread reply that mentions @AutoDev (clarification answers and context).</summary>
    ThreadReply,
}
