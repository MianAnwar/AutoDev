using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Data.Artifacts;
using AutoDev.Policy;
using AutoDev.Policy.Paths;

namespace AutoDev.Activities.LlmSteps.Steps;

/// <summary>
/// Step-specific code checks and output splitting (spec Section 5.2 "Guardrails" and "Verification" columns):
/// quarantine by exact match, the closed repo catalog and keyword heuristics for triage, candidate and citation
/// resolution, rooted-glob and protected-path checks for plans, PR text sanitizing, and eval candidates split out.
/// <c>content-safety-screen</c> searches every <c>intake.redacted</c> input for its quotes and writes one
/// <c>intake.screened</c> per input, in input order (finding HYG-4).
/// </summary>
public sealed class StepOutputProcessor(IPolicySource policy, IArtifactStore artifacts)
{
    /// <summary>The artifacts to write and any violations for <paramref name="stepId"/>.</summary>
    public async Task<StepOutput> ProcessAsync(string stepId, JsonElement output, IReadOnlyList<ArtifactRef> inputs, CancellationToken ct)
    {
        IReadOnlyList<string> types = LlmStepCatalog.Get(stepId).OutputTypes;
        var violations = new List<string>();
        var written = new List<StepArtifact>();
        JsonNode node = JsonNode.Parse(output.GetRawText())!;

        switch (stepId)
        {
            case LlmStepIds.ContentSafetyScreen:
                written.Add(new(ArtifactTypes.IntakeSafetyFlags, Bytes(node)));
                written.AddRange(await ScreenAsync(output, inputs, ct));
                break;

            case LlmStepIds.IntakeTriage:
                string result = output.GetProperty("result").GetString()!;
                JsonNode? payload = node[result == "brief" ? "brief" : "questions"];
                if (payload is null) { violations.Add($"$.{result}: required"); break; }
                if (result == "brief")
                {
                    string? repo = payload["repo"]?.GetValue<string>();
                    if (repo is not null && policy.Current.FindRepo(repo) is null) violations.Add("$.brief.repo: catalog");
                    string? component = payload["component"]?.GetValue<string>();
                    if (component is not null && !policy.Current.IsCatalogComponent(repo, component)) violations.Add("$.brief.component: catalog");
                    string summary = payload["summary"]?.GetValue<string>() ?? "";
                    // Keyword heuristics can set securitySensitive; no model output can clear it.
                    if (policy.Current.Routing.SecurityKeywords.Any(k => summary.Contains(k, StringComparison.OrdinalIgnoreCase)))
                        payload["securitySensitive"] = true;
                    written.Add(new(ArtifactTypes.IntakeCaseBrief, Bytes(payload)));
                }
                else written.Add(new(ArtifactTypes.IntakeQuestions, Bytes(payload)));
                break;

            case LlmStepIds.DuplicateJudge:
                var refs = output.GetProperty("candidates").EnumerateArray().Select(c => c.GetProperty("ref").GetString()).ToHashSet();
                if (output.GetProperty("verdict").GetString() == "duplicate" &&
                    (output.GetProperty("duplicateOf").ValueKind != JsonValueKind.String || !refs.Contains(output.GetProperty("duplicateOf").GetString())))
                    violations.Add("$.duplicateOf: candidate");
                written.Add(new(types[0], Bytes(node)));
                break;

            case LlmStepIds.DiagnosisSynthesizer:
                HashSet<string> evidence = await EvidenceIdsAsync(inputs, ct);
                int i = 0;
                foreach (JsonElement id in output.GetProperty("evidence").EnumerateArray())
                {
                    if (!evidence.Contains(id.GetString()!)) violations.Add($"$.evidence[{i}]: unresolved_citation");
                    i++;
                }
                written.Add(new(types[0], Bytes(node)));
                break;

            case LlmStepIds.SolutionPlanner:
                violations.AddRange(CheckPlanPaths(output));
                // TODO(spec §5.2): expand scope globs at the pinned SHA into an explicit file list (needs the sandbox repo map).
                written.Add(new(types[0], Bytes(node)));
                break;

            case LlmStepIds.PrNarrator:
                string title = PrTextSanitizer.Sanitize(output.GetProperty("title").GetString()!);
                string body = PrTextSanitizer.Sanitize(output.GetProperty("body").GetString()!);
                written.Add(new(ArtifactTypes.PrNarrative, Encoding.UTF8.GetBytes($"# {title}\n\n{body}\n")));
                break;

            case LlmStepIds.RetrospectiveAnalyst:
                written.Add(new(ArtifactTypes.LearningRetro, Bytes(node)));
                if (output.GetProperty("evalCandidates").GetArrayLength() > 0)
                    written.Add(new(ArtifactTypes.EvalCandidate, Bytes(new JsonObject { ["evalCandidates"] = node["evalCandidates"]!.DeepClone() })));
                break;

            default:
                written.Add(new(types[0], Bytes(node)));
                break;
        }
        return new StepOutput(written, violations);
    }

    // Every quote is looked up by exact match in every redacted input (spec Section 5.2). Matched spans are removed
    // from each input that holds them; a quote that matches no input cannot be placed, so every input is withheld.
    // The quarantine record names where each quote matched; each input gets one intake.screened, in input order.
    private async Task<List<StepArtifact>> ScreenAsync(JsonElement flags, IReadOnlyList<ArtifactRef> inputs, CancellationToken ct)
    {
        var redacted = new List<(ArtifactRef Ref, string Text)>();
        foreach (ArtifactRef input in inputs.Where(i => i.Type == ArtifactTypes.IntakeRedacted))
            redacted.Add((input, Encoding.UTF8.GetString(await artifacts.GetContentAsync(input, ct))));

        var spans = new JsonArray();
        var cuts = redacted.Select(_ => new List<(int Start, int End)>()).ToList();
        bool wholeMessage = redacted.Count == 0;
        foreach (JsonElement quote in flags.GetProperty("quotes").EnumerateArray())
        {
            string quoted = quote.GetProperty("text").GetString()!;
            int firstInput = -1, firstStart = -1;
            for (int r = 0; r < redacted.Count && quoted.Length > 0; r++)
            {
                for (int at = redacted[r].Text.IndexOf(quoted, StringComparison.Ordinal); at >= 0; at = redacted[r].Text.IndexOf(quoted, at + 1, StringComparison.Ordinal))
                {
                    cuts[r].Add((at, at + quoted.Length));
                    if (firstInput < 0) (firstInput, firstStart) = (r, at);
                }
            }
            if (firstInput < 0) wholeMessage = true;
            spans.Add(new JsonObject
            {
                ["type"] = quote.GetProperty("type").GetString(),
                ["input"] = firstInput < 0 ? null : redacted[firstInput].Ref.Id,
                ["start"] = firstStart,
                ["length"] = firstInput < 0 ? 0 : quoted.Length,
                ["text"] = quoted,
                ["exactMatch"] = firstInput >= 0,
            });
        }

        var written = new List<StepArtifact>();
        if (spans.Count > 0)
            written.Add(new(ArtifactTypes.IntakeQuarantine, Bytes(new JsonObject { ["visibleToAgents"] = false, ["wholeMessage"] = wholeMessage, ["spans"] = spans })));
        for (int r = 0; r < redacted.Count; r++)
        {
            string screened = wholeMessage
                ? $"[withheld: content-safety-screen quarantined message {redacted[r].Ref.Id}]"
                : RemoveSpans(redacted[r].Text, cuts[r]);
            written.Add(new(ArtifactTypes.IntakeScreened, Encoding.UTF8.GetBytes(screened), DataClasses.PiiTokenized, "tokenized", [redacted[r].Ref]));
        }
        return written;
    }

    // Overlapping spans are merged first; each removed span leaves a marker so the reader knows text was taken out.
    private static string RemoveSpans(string text, List<(int Start, int End)> cuts)
    {
        var result = new StringBuilder();
        int position = 0;
        foreach ((int start, int end) in cuts.OrderBy(c => c.Start))
        {
            if (end <= position) continue;
            if (start >= position) result.Append(text, position, start - position).Append("[quarantined]");
            position = end;
        }
        return result.Append(text, position, text.Length - position).ToString();
    }

    private async Task<HashSet<string>> EvidenceIdsAsync(IReadOnlyList<ArtifactRef> inputs, CancellationToken ct)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (ArtifactRef report in inputs.Where(i => i.Type == ArtifactTypes.InvestigationReport))
        {
            using JsonDocument document = JsonDocument.Parse(await artifacts.GetContentAsync(report, ct));
            if (document.RootElement.TryGetProperty("suspects", out JsonElement suspects))
                foreach (JsonElement suspect in suspects.EnumerateArray())
                    if (suspect.TryGetProperty("id", out JsonElement id) && id.GetString() is { } value) ids.Add(value);
        }
        return ids;
    }

    // Globs rooted at the repo root and unsafe paths are rejected; EvaluateRiskPolicy flags protected paths afterwards.
    private static IEnumerable<string> CheckPlanPaths(JsonElement plan)
    {
        int o = 0;
        foreach (JsonElement option in plan.GetProperty("options").EnumerateArray())
        {
            int p = 0;
            foreach (JsonElement path in option.GetProperty("scopePaths").EnumerateArray())
            {
                string value = path.GetString()!;
                string literal = Glob.LiteralPrefix(value);
                if (Glob.HasWildcard(value) && !literal.Contains('/')) yield return $"$.options[{o}].scopePaths[{p}]: rooted_glob";
                else if (RepoPaths.Normalize(Glob.HasWildcard(value) ? literal + "x" : value) is null) yield return $"$.options[{o}].scopePaths[{p}]: unsafe_path";
                p++;
            }
            o++;
        }
    }

    private static byte[] Bytes(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString(ArtifactJson.Options));
}
