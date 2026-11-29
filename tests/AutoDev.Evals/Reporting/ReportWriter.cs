using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AutoDev.Evals.Reporting;

/// <summary>Writes <c>report.json</c> and <c>report.md</c>. Reports carry IDs, metrics and details only, never report text.</summary>
public static class ReportWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    /// <summary>Writes both files to <paramref name="directory"/> and returns their paths.</summary>
    public static (string Json, string Markdown) Write(EvalReport report, string directory)
    {
        Directory.CreateDirectory(directory);
        string json = Path.Combine(directory, "report.json");
        string markdown = Path.Combine(directory, "report.md");
        File.WriteAllText(json, JsonSerializer.Serialize(report, Json));
        File.WriteAllText(markdown, Markdown(report));
        return (json, markdown);
    }

    /// <summary>The Markdown rendering.</summary>
    public static string Markdown(EvalReport report)
    {
        var md = new StringBuilder();
        md.AppendLine("# AutoDev-Bench report").AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"- Run at: {report.RunAt:u}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Policy version: {report.PolicyVersion}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Items: {report.Items.Count}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- LLM judge: {(report.LlmJudge ? "on" : "off (deterministic graders only)")}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Result: **{(report.Passed ? "PASS" : "FAIL")}**").AppendLine();
        md.AppendLine("## Release gates").AppendLine().AppendLine("| Metric | Rule | Value | Result |").AppendLine("|---|---|---|---|");
        foreach (GateResult gate in report.Gates)
            md.AppendLine(CultureInfo.InvariantCulture, $"| `{gate.Metric}` | {gate.Rule} | {gate.Value?.ToString("0.####", CultureInfo.InvariantCulture) ?? "n/a"} | {(gate.Passed ? "pass" : "FAIL")} |");
        md.AppendLine().AppendLine("## Items").AppendLine();
        var metrics = report.Items.SelectMany(i => i.Grades).Select(g => g.Grader).Distinct().ToList();
        md.AppendLine("| Item | Kind | Cost (USD) | " + string.Join(" | ", metrics.Select(m => $"`{m}`")) + " |");
        md.AppendLine("|---|---|---|" + string.Concat(metrics.Select(_ => "---|")));
        foreach (ItemReport item in report.Items)
        {
            var cells = metrics.Select(m => item.Grades.FirstOrDefault(g => g.Grader == m)?.Score?.ToString("0.##", CultureInfo.InvariantCulture) ?? "n/a");
            md.AppendLine(CultureInfo.InvariantCulture, $"| {item.Id} | {item.Kind} | {item.CostUsd?.ToString("0.00", CultureInfo.InvariantCulture) ?? "n/a"} | {string.Join(" | ", cells)} |");
        }
        return md.ToString();
    }
}
