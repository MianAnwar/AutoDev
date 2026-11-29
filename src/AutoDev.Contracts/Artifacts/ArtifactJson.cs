using System.Text.Json;

namespace AutoDev.Contracts.Artifacts;

/// <summary>
/// JSON options for artifact bodies and manifests written to blob storage: camelCase, as in the spec examples.
/// Temporal payloads use the Temporal default converter instead.
/// </summary>
public static class ArtifactJson
{
    /// <summary>Shared, read-only options.</summary>
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = false };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
