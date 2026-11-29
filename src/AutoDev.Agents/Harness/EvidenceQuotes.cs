using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace AutoDev.Agents.Harness;

/// <summary>
/// Quote hashes for cited evidence (spec Sections 2.3 row 15 and 5.3). <c>ValidateEvidence</c> checks each
/// <c>investigation.report</c> suspect's <c>lines</c>, <c>sha</c> and <c>quoteSha256</c> at the pinned SHA. A quote hash is
/// the lowercase hex SHA-256 of the cited lines joined with <c>\n</c>, each without its trailing <c>\r</c>, the same rule
/// as the sandbox controller's evidence validator.
/// </summary>
public static class EvidenceQuotes
{
    /// <summary>Parses <c>"12-30"</c>, <c>"12"</c> or <c>"L12-L30"</c> into a 1-based, inclusive range.</summary>
    public static bool TryParseLines(string? lines, out int start, out int end)
    {
        start = end = 0;
        string[] parts = (lines ?? "").Replace("L", "", StringComparison.Ordinal).Split('-', StringSplitOptions.TrimEntries);
        return parts.Length is 1 or 2
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out start)
            && int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out end)
            && start >= 1 && end >= start;
    }

    /// <summary>The quote hash of a <c>read_file</c> window's content.</summary>
    public static string Sha256(string content)
    {
        IEnumerable<string> lines = content.Split('\n').Select(l => l.EndsWith('\r') ? l[..^1] : l);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    /// <summary>
    /// Adds <c>quoteSha256</c> to each <c>suspects[]</c> entry of <paramref name="report"/> that cites the same path and
    /// line range as hashed <paramref name="evidence"/>. Other suspects keep no hash; the validator still checks their range.
    /// </summary>
    public static void AttachTo(JsonObject report, IReadOnlyList<EvidenceRecord> evidence)
    {
        if (report["suspects"] is not JsonArray suspects) return;
        foreach (JsonObject suspect in suspects.OfType<JsonObject>())
        {
            if (suspect["path"] is not JsonValue pathValue || !pathValue.TryGetValue(out string? path)) continue;
            if (suspect["lines"] is not JsonValue linesValue || !linesValue.TryGetValue(out string? lines)) continue;
            if (!TryParseLines(lines, out int start, out int end)) continue;
            EvidenceRecord? match = evidence.FirstOrDefault(e => e.QuoteSha256 is not null && e.Path == path &&
                TryParseLines(e.Lines, out int s, out int t) && (s, t) == (start, end));
            if (match is not null) suspect["quoteSha256"] = match.QuoteSha256;
        }
    }
}
