using System.Collections;

namespace AutoDev.Observability;

/// <summary>Start-up checks for telemetry hygiene (spec Sections 7.7 and 11.5).</summary>
public static class TelemetryGuards
{
    /// <summary>The prefix of the Anthropic SDK's telemetry variables; <c>..._TRACES_CONTENT_MODE=content</c> would capture prompts.</summary>
    public const string AnthropicOtelPrefix = "ANTHROPIC_OPEN_TELEMETRY";

    /// <summary>
    /// Throws when any <c>ANTHROPIC_OPEN_TELEMETRY*</c> variable is set. The message names the variables, never their values.
    /// </summary>
    public static void FailIfAnthropicOtelVariablesPresent(IDictionary environment)
    {
        var present = environment.Keys.OfType<string>()
            .Where(k => k.StartsWith(AnthropicOtelPrefix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToList();
        if (present.Count > 0)
            throw new InvalidOperationException($"Remove {string.Join(", ", present)}: AutoDev sets the Anthropic SDK content mode in code (spec Section 7.7)");
    }
}
