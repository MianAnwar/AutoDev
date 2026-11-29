using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;

namespace AutoDev.Sandbox.Controller.Repos;

/// <summary>One checked citation; <paramref name="Reason"/> is null when it is valid.</summary>
public sealed record EvidenceCitation(string Id, string Path, int StartLine, int EndLine, string? Reason);

/// <summary>The outcome of <c>ValidateEvidence</c>.</summary>
public sealed record EvidenceCheck(IReadOnlyList<EvidenceCitation> Valid, IReadOnlyList<EvidenceCitation> Dropped);

/// <summary>
/// <c>ValidateEvidence</c> (spec Sections 2.3 row 15 and 5.3): every cited line range must exist at the pinned SHA and,
/// when the citation carries a quote hash, the hash must match the cited lines. Invalid citations are dropped and counted,
/// never repaired. Reads <c>investigation.report</c> <c>suspects[]</c> (<c>id</c>, <c>path</c>, <c>lines</c>, <c>sha</c>,
/// <c>quoteSha256</c>) and <c>impact.analysis</c> <c>touchpoints[]</c> (paths must exist). A quote hash is the lowercase hex
/// SHA-256 of the cited lines joined with <c>\n</c>, each without its trailing <c>\r</c> (the same line rules as
/// <c>sandboxd</c>'s <c>read_file</c>).
/// </summary>
public static class EvidenceValidator
{
    public const string BadPath = "bad_path", MissingFile = "missing_file", BadRange = "bad_range", ShaMismatch = "sha_mismatch",
        QuoteMismatch = "quote_mismatch", Malformed = "malformed", TooMany = "too_many";

    /// <summary>At most this many citations are checked; the rest are dropped as <see cref="TooMany"/>.</summary>
    public const int MaxCitations = 200;

    /// <summary>Checks every citation of <paramref name="report"/> against <paramref name="snapshot"/> at <paramref name="pinSha"/>.</summary>
    public static async Task<EvidenceCheck> ValidateAsync(ReadOnlyMemory<byte> report, string pinSha, IRepoSnapshot snapshot, CancellationToken cancellationToken)
    {
        using JsonDocument document = JsonDocument.Parse(report, new JsonDocumentOptions { MaxDepth = 32 });
        var valid = new List<EvidenceCitation>();
        var dropped = new List<EvidenceCitation>();
        int index = 0;
        foreach ((JsonElement element, bool isTouchpoint) in Citations(document.RootElement))
        {
            index++;
            string id = Text(element, "id") ?? $"#{index.ToString(CultureInfo.InvariantCulture)}";
            string path = Text(element, "path") ?? "";
            if (index > MaxCitations)
            {
                dropped.Add(new EvidenceCitation(id, path, 0, 0, TooMany));
                continue;
            }
            EvidenceCitation result = isTouchpoint
                ? await CheckTouchpointAsync(id, path, snapshot, cancellationToken)
                : await CheckSuspectAsync(element, id, path, pinSha, snapshot, cancellationToken);
            (result.Reason is null ? valid : dropped).Add(result);
        }
        return new EvidenceCheck(valid, dropped);
    }

    /// <summary>The <c>investigation.validation</c> body.</summary>
    public static byte[] ToJson(EvidenceCheck check, RepoPin pin, ArtifactRef report) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        schemaVersion = 1,
        repo = pin.Repo.FullName(),
        sha = pin.BaseSha,
        report = new { id = report.Id, sha256 = report.Sha256, type = report.Type },
        validCount = check.Valid.Count,
        droppedCount = check.Dropped.Count,
        valid = check.Valid.Select(c => new { id = c.Id, path = c.Path, startLine = c.StartLine, endLine = c.EndLine }),
        dropped = check.Dropped.Select(c => new { id = c.Id, path = c.Path, reason = c.Reason }),
    }, ArtifactJson.Options);

    /// <summary>The lines of <paramref name="text"/>: split on <c>\n</c>, trailing <c>\r</c> removed, no extra line after a final newline.</summary>
    public static string[] Lines(string text)
    {
        if (text.Length == 0) return [];
        string[] lines = text.Split('\n');
        int count = text.EndsWith('\n') ? lines.Length - 1 : lines.Length;
        return lines.Take(count).Select(l => l.EndsWith('\r') ? l[..^1] : l).ToArray();
    }

    /// <summary>The quote hash of lines <paramref name="start"/>..<paramref name="end"/> (1-based, inclusive).</summary>
    public static string QuoteSha256(string[] lines, int start, int end) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines[(start - 1)..end]))));

    /// <summary>Parses <c>lines</c>: <c>"12-30"</c>, <c>"12"</c>, <c>12</c>, <c>[12, 30]</c> or <c>{"start": 12, "end": 30}</c>.</summary>
    public static bool TryParseLines(JsonElement lines, out int start, out int end)
    {
        start = end = 0;
        switch (lines.ValueKind)
        {
            case JsonValueKind.Number when lines.TryGetInt32(out start):
                end = start;
                return true;
            case JsonValueKind.String:
                string[] parts = lines.GetString()!.Replace("L", "", StringComparison.Ordinal).Split('-', StringSplitOptions.TrimEntries);
                return parts.Length is 1 or 2
                    && int.TryParse(parts[0], CultureInfo.InvariantCulture, out start)
                    && int.TryParse(parts[^1], CultureInfo.InvariantCulture, out end);
            case JsonValueKind.Array when lines.GetArrayLength() == 2:
                return lines[0].TryGetInt32(out start) && lines[1].TryGetInt32(out end);
            case JsonValueKind.Object:
                return lines.TryGetProperty("start", out JsonElement s) && s.TryGetInt32(out start)
                    && lines.TryGetProperty("end", out JsonElement e) && e.TryGetInt32(out end);
            default:
                return false;
        }
    }

    private static IEnumerable<(JsonElement Element, bool IsTouchpoint)> Citations(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) yield break;
        if (root.TryGetProperty("suspects", out JsonElement suspects) && suspects.ValueKind == JsonValueKind.Array)
            foreach (JsonElement suspect in suspects.EnumerateArray()) yield return (suspect, false);
        if (root.TryGetProperty("touchpoints", out JsonElement touchpoints) && touchpoints.ValueKind == JsonValueKind.Array)
            foreach (JsonElement touchpoint in touchpoints.EnumerateArray()) yield return (touchpoint, true);
    }

    private static async Task<EvidenceCitation> CheckSuspectAsync(JsonElement suspect, string id, string path, string pinSha, IRepoSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (suspect.ValueKind != JsonValueKind.Object) return new(id, path, 0, 0, Malformed);
        if (!IsSafePath(path)) return new(id, path, 0, 0, BadPath);
        if (!suspect.TryGetProperty("lines", out JsonElement linesElement) || !TryParseLines(linesElement, out int start, out int end))
            return new(id, path, 0, 0, Malformed);
        string? sha = Text(suspect, "sha");
        if (sha is { Length: > 0 } && (sha.Length < 7 || !pinSha.StartsWith(sha, StringComparison.OrdinalIgnoreCase)))
            return new(id, path, start, end, ShaMismatch);
        string[]? lines = await snapshot.ReadLinesAsync(path, cancellationToken);
        if (lines is null) return new(id, path, start, end, MissingFile);
        if (start < 1 || end < start || end > lines.Length) return new(id, path, start, end, BadRange);
        string? quote = Text(suspect, "quoteSha256");
        if (quote is { Length: > 0 } && !string.Equals(quote, QuoteSha256(lines, start, end), StringComparison.OrdinalIgnoreCase))
            return new(id, path, start, end, QuoteMismatch);
        return new(id, path, start, end, null);
    }

    private static async Task<EvidenceCitation> CheckTouchpointAsync(string id, string path, IRepoSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (!IsSafePath(path)) return new(id, path, 0, 0, BadPath);
        return await snapshot.ExistsAsync(path.TrimEnd('/'), cancellationToken) ? new(id, path, 0, 0, null) : new(id, path, 0, 0, MissingFile);
    }

    private static bool IsSafePath(string path) =>
        path.Length is > 0 and <= 1024
        && path[0] != '/'
        && !path.Any(c => char.IsControl(c) || c is '\\' or ':')
        && !path.TrimEnd('/').Split('/').Any(s => s is "" or "." or ".." || s.Equals(".git", StringComparison.OrdinalIgnoreCase));

    private static string? Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value)
            ? value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), _ => null }
            : null;
}
