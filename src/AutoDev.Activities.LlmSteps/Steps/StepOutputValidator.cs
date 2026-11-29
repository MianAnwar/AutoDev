using System.Text.Json;
using AutoDev.Activities.LlmSteps.Config;

namespace AutoDev.Activities.LlmSteps.Steps;

/// <summary>
/// Validates a step output against its closed schema (types, enums, required and no extra properties) and the
/// registry's length and range limits (spec Section 5.1). Errors are JSON paths and rule names only, never values.
/// </summary>
public static class StepOutputValidator
{
    /// <summary>Every violation in <paramref name="value"/>.</summary>
    public static IReadOnlyList<string> Validate(JsonElement value, IReadOnlyDictionary<string, JsonElement> schema, IReadOnlyDictionary<string, FieldLimit> limits)
    {
        var errors = new List<string>();
        Check(value, JsonSerializer.SerializeToElement(schema), "$", errors);
        foreach (var (path, limit) in limits)
            foreach (var (at, node) in Resolve(value, path))
                CheckLimit(node, limit, at, errors);
        return errors;
    }

    private static void Check(JsonElement value, JsonElement schema, string path, List<string> errors)
    {
        if (schema.TryGetProperty("type", out JsonElement type) && !TypeMatches(value, type))
        {
            errors.Add($"{path}: type");
            return;
        }
        if (schema.TryGetProperty("enum", out JsonElement allowed) && !allowed.EnumerateArray().Any(a => SameValue(a, value)))
            errors.Add($"{path}: enum");

        if (value.ValueKind == JsonValueKind.Object && schema.TryGetProperty("properties", out JsonElement properties))
        {
            if (schema.TryGetProperty("required", out JsonElement required))
                foreach (JsonElement name in required.EnumerateArray())
                    if (!value.TryGetProperty(name.GetString()!, out _)) errors.Add($"{path}.{name.GetString()}: required");
            bool closed = schema.TryGetProperty("additionalProperties", out JsonElement extra) && extra.ValueKind == JsonValueKind.False;
            foreach (JsonProperty property in value.EnumerateObject())
            {
                if (properties.TryGetProperty(property.Name, out JsonElement propertySchema)) Check(property.Value, propertySchema, $"{path}.{property.Name}", errors);
                else if (closed) errors.Add($"{path}: additionalProperties");
            }
        }
        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement items))
        {
            int i = 0;
            foreach (JsonElement item in value.EnumerateArray()) Check(item, items, $"{path}[{i++}]", errors);
        }
    }

    private static bool TypeMatches(JsonElement value, JsonElement type) =>
        type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Any(t => KindMatches(value, t.GetString())) : KindMatches(value, type.GetString());

    private static bool KindMatches(JsonElement value, string? type) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => false,
    };

    private static bool SameValue(JsonElement a, JsonElement b) =>
        a.ValueKind == b.ValueKind && a.GetRawText() == b.GetRawText();

    // Paths look like $.a.b, $.items[].field; [] visits every element.
    private static IEnumerable<(string Path, JsonElement Node)> Resolve(JsonElement root, string path)
    {
        IEnumerable<(string, JsonElement)> current = [("$", root)];
        foreach (string segment in path.TrimStart('$').Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            bool each = segment.EndsWith("[]", StringComparison.Ordinal);
            string name = each ? segment[..^2] : segment;
            current = current.SelectMany(c =>
            {
                (string at, JsonElement node) = c;
                if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty(name, out JsonElement child)) return [];
                if (!each) return new[] { ($"{at}.{name}", child) };
                return child.ValueKind == JsonValueKind.Array
                    ? child.EnumerateArray().Select((item, i) => ($"{at}.{name}[{i}]", item))
                    : [];
            }).ToList();
        }
        return current;
    }

    private static void CheckLimit(JsonElement node, FieldLimit limit, string path, List<string> errors)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Array:
                int count = node.GetArrayLength();
                if (limit.MinItems is { } min && count < min) errors.Add($"{path}: minItems");
                if (limit.MaxItems is { } max && count > max) errors.Add($"{path}: maxItems");
                break;
            case JsonValueKind.String:
                if (limit.MaxLength is { } length && node.GetString()!.Length > length) errors.Add($"{path}: maxLength");
                break;
            case JsonValueKind.Number:
                double number = node.GetDouble();
                if (limit.Min is { } low && number < low) errors.Add($"{path}: minimum");
                if (limit.Max is { } high && number > high) errors.Add($"{path}: maximum");
                break;
        }
    }
}
