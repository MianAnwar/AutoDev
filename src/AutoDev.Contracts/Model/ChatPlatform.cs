using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Chat platforms (metric label <c>channel</c>, spec Section 7.4).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChatPlatform>))]
public enum ChatPlatform
{
    Slack,
    Teams,
}
