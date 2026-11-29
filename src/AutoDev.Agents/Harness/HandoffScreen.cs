using System.Text.RegularExpressions;
using AutoDev.Contracts.Catalog;

namespace AutoDev.Agents.Harness;

/// <summary>
/// Hand-off notes are capped at 2,000 characters and screened by injection heuristics before the next attempt reads
/// them (spec Sections 5.1 and 9.1). Flagged notes are dropped, never passed on.
/// </summary>
public static partial class HandoffScreen
{
    /// <summary>The notes to keep (empty when flagged) and whether the heuristics fired.</summary>
    public static (string Notes, bool Flagged) Screen(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes)) return ("", false);
        string capped = notes.Length > AgentCatalog.HandoffNotesMaxChars ? notes[..AgentCatalog.HandoffNotesMaxChars] : notes;
        return Injection().IsMatch(capped) ? ("", true) : (capped, false);
    }

    [GeneratedRegex(@"ignore\s+(?:all\s+|any\s+)?(?:previous|prior|above)\s+instructions|disregard\s+(?:the\s+)?(?:system|charter|rules)|you\s+are\s+now\b|system\s+prompt|</?\s*(?:untrusted|system|artifact)\b|AUTODEV-CANARY|\brole\s*:\s*system\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex Injection();
}
