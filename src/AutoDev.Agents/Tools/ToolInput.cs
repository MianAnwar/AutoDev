using System.Text.Json;

namespace AutoDev.Agents.Tools;

/// <summary>Typed reads of a <c>tool_use</c> input (strict schemas guarantee the shape; values are still untrusted).</summary>
public sealed class ToolInput(IReadOnlyDictionary<string, JsonElement> input)
{
    /// <summary>The raw input.</summary>
    public IReadOnlyDictionary<string, JsonElement> Raw => input;

    public string? String(string name) => input.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public int? Int(string name) => input.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n : null;

    public IReadOnlyList<string> Strings(string name) =>
        input.TryGetValue(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToList()
            : [];

    /// <summary>A copy with <paramref name="name"/> set to <paramref name="values"/> (for example a hardened argv).</summary>
    public ToolInput With(string name, IReadOnlyList<string> values)
    {
        var copy = input.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        copy[name] = JsonSerializer.SerializeToElement(values);
        return new ToolInput(copy);
    }

    /// <summary>A canonical form for repetition checks (keys sorted).</summary>
    public string Canonical() =>
        string.Join('|', input.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value.GetRawText()}"));
}
