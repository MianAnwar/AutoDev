using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Gates;

/// <summary>Who a reminder rung pings (spec Section 8.4 escalation ladders).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReminderAudience>))]
public enum ReminderAudience
{
    /// <summary>The case thread.</summary>
    Thread,
    /// <summary>The owning team's channel.</summary>
    TeamChannel,
    EngineeringManager,
    Director,
    /// <summary>A direct message with a portal link (gate card not delivered after 1 h).</summary>
    DirectMessage,
}
