using System.Text.Json;

namespace AutoDev.Edge.Security.Verification;

/// <summary>Small helpers for reading routing fields from webhook JSON without binding whole payloads.</summary>
public static class Json
{
    /// <summary>The string at <paramref name="path"/>, or null when any segment is absent or not a string.</summary>
    public static string? Text(JsonElement element, params ReadOnlySpan<string> path)
    {
        JsonElement current = element;
        foreach (string segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current)) return null;
        }
        return current.ValueKind == JsonValueKind.String ? current.GetString() : null;
    }

    /// <summary>The 64-bit integer at <paramref name="path"/>, or null.</summary>
    public static long? Number(JsonElement element, params ReadOnlySpan<string> path)
    {
        JsonElement current = element;
        foreach (string segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current)) return null;
        }
        return current.ValueKind == JsonValueKind.Number && current.TryGetInt64(out long value) ? value : null;
    }

    /// <summary>True when the value at <paramref name="path"/> is JSON <c>true</c>.</summary>
    public static bool Flag(JsonElement element, params ReadOnlySpan<string> path)
    {
        JsonElement current = element;
        foreach (string segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current)) return false;
        }
        return current.ValueKind == JsonValueKind.True;
    }
}
