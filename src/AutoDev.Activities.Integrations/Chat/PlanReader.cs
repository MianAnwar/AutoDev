using System.Text;
using System.Text.Json;
using AutoDev.GitHubApps.Text;

namespace AutoDev.Activities.Integrations.Chat;

/// <summary>
/// Reads the allowlisted fields of <c>plan.options</c>, <c>plan.critique</c> and <c>plan.risk</c> (spec Section 5.2
/// schemas) for the proposal package, and renders its Markdown with model text neutralized.
/// </summary>
public static class PlanReader
{
    /// <summary>The card-facing summary.</summary>
    public static ProposalSummary Summarize(string caseId, int planVersion, string planSha256, decimal estimateUsd, JsonElement plan, JsonElement critique, JsonElement risk)
    {
        var options = new List<ProposalOption>();
        if (plan.TryGetProperty("options", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement o in list.EnumerateArray())
            {
                options.Add(new ProposalOption(Str(o, "id") ?? "?", Str(o, "title") ?? "", Strings(o, "scopePaths").Concat(Strings(o, "newFiles")).ToList(),
                    o.TryGetProperty("estimatedLines", out JsonElement lines) && lines.TryGetInt32(out int n) ? n : 0, Strings(o, "tests").Count, Strings(o, "newDependencies")));
            }
        }
        var blocking = new List<string>();
        if (critique.TryGetProperty("blocking", out JsonElement b) && b.ValueKind == JsonValueKind.Array)
            blocking.AddRange(b.EnumerateArray().Select(x => Str(x, "code")).OfType<string>());
        return new ProposalSummary(caseId, planVersion, planSha256, Str(plan, "recommended"), Str(risk, "tier"), estimateUsd, options, blocking,
            Strings(critique, "advisory").Count);
    }

    /// <summary>The Markdown rendering for the portal and Jira (model text neutralized).</summary>
    public static string Markdown(ProposalSummary summary)
    {
        var text = new StringBuilder();
        text.Append(System.Globalization.CultureInfo.InvariantCulture, $"## Plan v{summary.PlanVersion} (sha256:{summary.PlanSha256[..Math.Min(8, summary.PlanSha256.Length)]})\n\n");
        foreach (ProposalOption o in summary.Options)
        {
            string recommended = o.Id == summary.Recommended ? " (recommended)" : "";
            text.Append(System.Globalization.CultureInfo.InvariantCulture,
                $"- Option {o.Id}{recommended}: {GitHubTextSanitizer.SingleLine(o.Title, 200)}; {o.ScopePaths.Count} files, about {o.EstimatedLines} lines, {o.TestCount} tests\n");
        }
        if (summary.BlockingFindings.Count > 0) text.Append($"\nBlocking critique findings: {string.Join(", ", summary.BlockingFindings)}\n");
        return text.ToString();
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<string> Strings(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];
}
