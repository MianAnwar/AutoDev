using System.Text;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Data.Artifacts;

namespace AutoDev.Policy.Activities;

/// <summary>Reads artifact bodies for policy evaluation. Values are used for decisions only, never logged.</summary>
internal static class ArtifactJsonReader
{
    public static async Task<JsonElement> ReadAsync(IArtifactStore store, ArtifactRef artifact, CancellationToken ct)
    {
        byte[] content = await store.GetContentAsync(artifact, ct);
        using JsonDocument document = JsonDocument.Parse(content);
        return document.RootElement.Clone();
    }

    public static async Task<string> ReadTextAsync(IArtifactStore store, ArtifactRef artifact, CancellationToken ct) =>
        Encoding.UTF8.GetString(await store.GetContentAsync(artifact, ct));

    public static string? String(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static bool Bool(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    public static int? Int(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int number) ? number : null;

    public static IReadOnlyList<string> Strings(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToList()
            : [];
}
