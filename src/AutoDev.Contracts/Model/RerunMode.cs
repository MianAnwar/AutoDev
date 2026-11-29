using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Re-run modes of spec Section 4.7 (Shadow runs as <c>PhaseReplayWorkflow</c> instead).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RerunMode>))]
public enum RerunMode
{
    /// <summary>Same inputs and config.</summary>
    Retry,
    /// <summary>New config or added human guidance.</summary>
    Override,
    /// <summary>A new <c>RepoPin</c>.</summary>
    Rebase,
}
