using System.Text.Json;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// The allowlisted fields of <c>intake.case_brief</c> that may leave AutoDev (spec Section 6.4: summary, kind, severity,
/// component). <c>observed</c>, <c>repro</c> and notes never do.
/// </summary>
public sealed record BriefFields(string? Summary, string? Kind, string? Severity, string? Component)
{
    /// <summary>Reads the allowlisted fields from a brief document.</summary>
    public static BriefFields From(JsonElement brief) => new(Str(brief, "summary"), Str(brief, "kind"), Str(brief, "severity"), Str(brief, "component"));

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
