using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Blob containers (spec Sections 6.1 and 6.2). <c>restricted</c> is readable only through PIM.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ArtifactContainer>))]
public enum ArtifactContainer
{
    [JsonStringEnumMemberName("clean")]
    Clean,
    [JsonStringEnumMemberName("restricted")]
    Restricted,
    [JsonStringEnumMemberName("replays")]
    Replays,
}
