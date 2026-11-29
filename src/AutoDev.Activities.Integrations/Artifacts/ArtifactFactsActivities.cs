using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Data.Artifacts;
using AutoDev.Policy.Paths;
using Microsoft.Extensions.Options;

namespace AutoDev.Activities.Integrations.Artifacts;

/// <summary>
/// The deterministic bridge from structured LLM-step artifacts to workflow routing (spec Sections 4.4 and 5.2). It reads
/// an artifact, checks its sha256 and type, and returns only the allowlisted <see cref="FactKeys"/> as enums, numbers,
/// IDs and repo paths. For <c>plan.options</c> it expands the option's scope globs at the pinned SHA through the
/// read-only GitHub reader, with the same glob rules the Policy Enforcement Point applies. An artifact that does not
/// match its step schema fails closed with non-retryable <c>SchemaInvalid</c>.
/// </summary>
public sealed partial class ArtifactFactsActivities(IArtifactStore store, IGitHubReader github, IOptions<ArtifactFactsOptions> options) : IArtifactFactsActivities
{
    /// <summary>A scope glob that matches more files than this is rejected (Section 5.2).</summary>
    public const int MaxFilesPerGlob = 50;

    /// <summary>At most this many scope paths, new files and dependencies are read from an option.</summary>
    public const int MaxListEntries = 50;

    /// <summary>The expanded scope is capped so the result stays far below the 256 KB payload limit (Section 4.2).</summary>
    public const int MaxScopeFiles = 500, MaxScopeChars = 128 * 1024;

    private static readonly string[] Kinds = ["bug", "feature", "question", "other"];
    private static readonly string[] OptionIds = ["A", "B", "C"];
    private static readonly string[] CiClasses = ["flaky", "infrastructure", "caused_by_change", "pre_existing"];

    /// <inheritdoc />
    public async Task<ArtifactFacts> ReadArtifactFactsAsync(ArtifactFactsRequest request)
    {
        CancellationToken ct = ActivityFailures.Token;
        byte[] content;
        try
        {
            content = await store.GetContentAsync(request.Artifact, ct);
        }
        catch (ArtifactHashMismatchException)
        {
            throw ActivityFailures.NonRetryable(ErrorTypes.HashMismatch);
        }
        // The store verifies on read; both checks are repeated here because routing decisions rest on these bytes.
        if (!string.Equals(Convert.ToHexStringLower(SHA256.HashData(content)), request.Artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            throw ActivityFailures.NonRetryable(ErrorTypes.HashMismatch);
        if ((await store.GetManifestAsync(request.Artifact.Id, ct))?.Type != request.Artifact.Type)
            throw ActivityFailures.NonRetryable(ErrorTypes.BadRequest);

        using JsonDocument document = Parse(content);
        JsonElement root = document.RootElement;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        switch (request.Artifact.Type)
        {
            case ArtifactTypes.IntakeCaseBrief:
                values[FactKeys.Kind] = Enum(root, "kind", Kinds);
                return Facts(values);

            case ArtifactTypes.IntakeDuplicateVerdict:
                values[FactKeys.Confidence] = Number(root, "confidence", 0, 1);
                // Only a "duplicate" verdict names the duplicate; "related_not_duplicate" never closes a case.
                if (String(root, "verdict") == "duplicate") values[FactKeys.DuplicateOf] = Id(root, "duplicateOf");
                return Facts(values);

            case ArtifactTypes.PlanCritique:
            case ArtifactTypes.ReviewFindings:
                values[FactKeys.Blocking] = Array(root, "blocking").GetArrayLength() > 0 ? "true" : "false";
                return Facts(values);

            case ArtifactTypes.CiTriage:
                values[FactKeys.CiClass] = Enum(root, "class", CiClasses);
                return Facts(values);

            case ArtifactTypes.IntakeSafetyFlags:
                values[FactKeys.Injection] = Boolean(root, "injection") ? "true" : "false";
                values[FactKeys.RiskDelta] = Integer(root, "riskDelta") is var delta and <= 1 ? delta.ToString(CultureInfo.InvariantCulture) : throw Invalid();
                return Facts(values);

            case ArtifactTypes.PlanOptions:
                return await PlanFactsAsync(root, request, ct);

            default:
                throw ActivityFailures.NonRetryable(ErrorTypes.BadRequest);
        }
    }

    // The option's scope at the pin: explicit paths as written, globs expanded into the files they match (Section 5.2).
    private async Task<ArtifactFacts> PlanFactsAsync(JsonElement plan, ArtifactFactsRequest request, CancellationToken ct)
    {
        string recommended = Enum(plan, "recommended", OptionIds);
        string optionId = request.OptionId ?? recommended;
        JsonElement option = Array(plan, "options").EnumerateArray()
            .FirstOrDefault(o => o.ValueKind == JsonValueKind.Object && String(o, "id") == optionId);
        if (option.ValueKind != JsonValueKind.Object) throw Invalid();

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [FactKeys.RecommendedOption] = recommended,
            [FactKeys.EstimatedLines] = Integer(option, "estimatedLines").ToString(CultureInfo.InvariantCulture),
            // TODO(spec §10.10): the p50 and p90 pre-flight estimate by repo, kind and size needs outcome history; a
            // configured draft-PR figure stands in until CollectOutcomeMetrics exists.
            [FactKeys.EstimateUsd] = options.Value.DraftPrEstimateUsd.ToString(CultureInfo.InvariantCulture),
        };

        List<string> newFiles = Strings(option, "newFiles").Select(p => RepoPaths.Normalize(p) ?? throw Invalid())
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        List<string> dependencies = Strings(option, "newDependencies").Select(d => Dependency().IsMatch(d) ? d : throw Invalid())
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        IReadOnlyList<string> scope = await ExpandAsync(Strings(option, "scopePaths"), newFiles, request.Pin, ct);
        return new ArtifactFacts(values, scope, newFiles, dependencies);
    }

    // Paths exist at the pin or are declared new; a glob is rooted below a directory and matches 1 to 50 files.
    // Without a pin, entries are only validated and returned as written.
    private async Task<IReadOnlyList<string>> ExpandAsync(IReadOnlyList<string> entries, List<string> newFiles, RepoPin? pin, CancellationToken ct)
    {
        HashSet<string>? tree = pin is null ? null : (await github.ListFilesAsync(pin.Repo, pin.BaseSha, ct)).ToHashSet(StringComparer.Ordinal);
        var expanded = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string raw in entries)
        {
            string entry = raw.Trim();
            if (!Glob.HasWildcard(entry))
            {
                string path = RepoPaths.Normalize(entry) ?? throw Invalid();
                if (tree is not null && !tree.Contains(path) && !newFiles.Contains(path)) throw Invalid();
                expanded.Add(path);
                continue;
            }
            string literal = Glob.LiteralPrefix(entry);
            if (!literal.Contains('/') || RepoPaths.Normalize(literal + "x") is null) throw Invalid();
            if (tree is null)
            {
                expanded.Add(entry);
                continue;
            }
            List<string> matches = tree.Where(f => Glob.IsMatch(entry, f)).ToList();
            bool declaredNew = newFiles.Any(f => Glob.IsMatch(entry, f));
            if (matches.Count > MaxFilesPerGlob || (matches.Count == 0 && !declaredNew)) throw Invalid();
            expanded.UnionWith(matches);
        }
        if (expanded.Count > MaxScopeFiles || expanded.Sum(p => p.Length) > MaxScopeChars) throw Invalid();
        return [.. expanded];
    }

    private static ArtifactFacts Facts(Dictionary<string, string> values) => new(values, [], [], []);

    private static JsonDocument Parse(byte[] content)
    {
        try
        {
            JsonDocument document = JsonDocument.Parse(content);
            if (document.RootElement.ValueKind == JsonValueKind.Object) return document;
            document.Dispose();
        }
        catch (JsonException)
        {
        }
        throw Invalid();
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Enum(JsonElement element, string name, string[] allowed) =>
        String(element, name) is { } value && allowed.Contains(value, StringComparer.Ordinal) ? value : throw Invalid();

    private static string Id(JsonElement element, string name) =>
        String(element, name) is { } value && Identifier().IsMatch(value) ? value : throw Invalid();

    private static string Number(JsonElement element, string name, double min, double max) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.GetDouble() is var n && n >= min && n <= max
            ? n.ToString("R", CultureInfo.InvariantCulture)
            : throw Invalid();

    private static bool Boolean(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw Invalid();

    private static int Integer(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) && n >= 0 ? n : throw Invalid();

    private static JsonElement Array(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array ? value : throw Invalid();

    private static IReadOnlyList<string> Strings(JsonElement element, string name)
    {
        var list = Array(element, name).EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString()! : throw Invalid()).ToList();
        return list.Count <= MaxListEntries ? list : throw Invalid();
    }

    private static Exception Invalid() => ActivityFailures.NonRetryable(ErrorTypes.SchemaInvalid);

    // A case ID (AD-2026-004211) or a Jira key (TK-2291): the only references a duplicate verdict may name.
    [GeneratedRegex(@"^(?:AD-\d{4}-\d{6}|[A-Z][A-Z0-9]{1,9}-\d{1,9})$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Identifier();

    // A package reference such as "NodaTime 3.1.11" or "@scope/pkg@1.2.0": one line, no markup.
    [GeneratedRegex(@"^[A-Za-z0-9@][A-Za-z0-9@/._:+ -]{0,99}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Dependency();
}
