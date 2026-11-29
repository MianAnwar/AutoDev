using System.Text.Json;
using System.Text.RegularExpressions;

namespace AutoDev.Agents.Harness;

/// <summary>
/// The test names in a <c>submit_repro</c> call (spec Section 5.3; <c>AgentRunResult.ReproTestNames</c>). They are
/// model-chosen and travel in Temporal history, so only fully qualified identifiers (<c>Namespace.Class.Method</c>)
/// pass, never free text. <c>ConfirmRepro</c> validates them again before building its test filter.
/// </summary>
public static partial class ReproTestNames
{
    /// <summary>At most this many names per submission.</summary>
    public const int MaxNames = 10;

    /// <summary>At most this many characters per name.</summary>
    public const int MaxLength = 300;

    /// <summary>True for a fully qualified test method name.</summary>
    public static bool IsValid(string name) => name.Length <= MaxLength && Identifier().IsMatch(name);

    /// <summary>The valid, distinct names of a submission, at most <see cref="MaxNames"/>.</summary>
    public static IReadOnlyList<string> From(JsonElement? submitted)
    {
        if (submitted is not { ValueKind: JsonValueKind.Object } body || !body.TryGetProperty("testNames", out JsonElement names) ||
            names.ValueKind != JsonValueKind.Array)
            return [];
        return [.. names.EnumerateArray().Where(n => n.ValueKind == JsonValueKind.String).Select(n => n.GetString()!)
            .Where(IsValid).Distinct(StringComparer.Ordinal).Take(MaxNames)];
    }

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();
}
