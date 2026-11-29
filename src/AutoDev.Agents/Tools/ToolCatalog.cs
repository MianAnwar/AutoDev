using System.Text.Json;
using Anthropic.Models.Messages;

namespace AutoDev.Agents.Tools;

/// <summary>
/// Tool definitions sent to the model (spec Sections 5.1, 5.3 and 11.4): strict custom tools with closed schemas, the
/// Anthropic-defined text editor for the Implementer, and the agent's terminal submit tool from <c>autodev-config</c>.
/// Tools are sorted by name and fixed per run, so the cached prefix never changes.
/// </summary>
public static class ToolCatalog
{
    // Declared before the table that uses them: static fields initialize in textual order.
    private static readonly object Str = new { type = "string" };
    private static readonly object Int = new { type = "integer" };
    private static readonly object StrArray = new { type = "array", items = new { type = "string" } };

    private static readonly IReadOnlyDictionary<string, (string Description, object Schema)> Custom = new Dictionary<string, (string, object)>
    {
        [ToolNames.SearchCode] = ("Search the repository with a ripgrep pattern, optionally limited by a path glob.",
            Schema(new { query = Str, pathGlob = Str }, "query", "pathGlob")),
        [ToolNames.ReadFile] = ("Read lines startLine..endLine (1-based, inclusive, at most 400 lines) of a repo file.",
            Schema(new { path = Str, startLine = Int, endLine = Int }, "path", "startLine", "endLine")),
        [ToolNames.ListDir] = ("List a repo directory.", Schema(new { path = Str }, "path")),
        [ToolNames.GitLog] = ("Show the last n commits touching a path.", Schema(new { path = Str, n = Int }, "path", "n")),
        [ToolNames.GitBlame] = ("Blame a line range of a file.", Schema(new { path = Str, startLine = Int, endLine = Int }, "path", "startLine", "endLine")),
        [ToolNames.GitShow] = ("Show a file at a commit.", Schema(new { sha = Str, path = Str }, "sha", "path")),
        [ToolNames.GitDiff] = ("Show the workspace diff for the given paths (empty: all).", Schema(new { paths = StrArray }, "paths")),
        [ToolNames.RecordEvidence] = ("Record one piece of evidence: an ID you choose, the path, the line range (for example 40-52) and the claim.",
            Schema(new { id = Str, path = Str, lines = Str, claim = Str }, "id", "path", "lines", "claim")),
        [ToolNames.WriteTestFile] = ("Write a test file under tests/** (synthetic data only).", Schema(new { path = Str, content = Str }, "path", "content")),
        [ToolNames.RunBuild] = ("Build the solution in the sandbox.", Schema(new { })),
        [ToolNames.RunTests] = ("Run tests with a dotnet test --filter expression.", Schema(new { filter = Str }, "filter")),
        [ToolNames.RunFormat] = ("Run dotnet format on the workspace.", Schema(new { })),
        [ToolNames.RunCommand] = ("Run one allowlisted command as argv (no shell): dotnet build|test|format|restore|list, read-only git log|show|diff|status|blame, rg, ls, cat, head, tail, wc.",
            Schema(new { argv = StrArray }, "argv")),
        [ToolNames.RequestScopeChange] = ("Ask the approvers to widen the approved scope; this ends the run.",
            Schema(new { paths = StrArray, reason = Str }, "paths", "reason")),
    };

    /// <summary>The sorted tool list for an agent's allowlist plus its submit tool.</summary>
    public static List<ToolUnion> For(IReadOnlyList<string> allowed, string submitTool, JsonElement submitSchema)
    {
        var tools = new SortedDictionary<string, ToolUnion>(StringComparer.Ordinal);
        foreach (string name in allowed)
        {
            if (name == ToolNames.TextEditor) tools[name] = new ToolUnion(new ToolTextEditor20250728());
            else if (name == submitTool) tools[name] = StrictTool(name, "Submit your final result. Call it exactly once.", submitSchema);
            else if (Custom.TryGetValue(name, out var tool)) tools[name] = StrictTool(name, tool.Description, JsonSerializer.SerializeToElement(tool.Schema));
            else throw new InvalidDataException($"Tool {name} has no definition");
        }
        if (!tools.ContainsKey(submitTool)) throw new InvalidDataException($"The allowlist does not include {submitTool}");
        return tools.Values.ToList();
    }

    private static ToolUnion StrictTool(string name, string description, JsonElement schema)
    {
        var raw = schema.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
        return new ToolUnion(new Tool { Name = name, Description = description, InputSchema = InputSchema.FromRawUnchecked(raw), Strict = true });
    }

    private static object Schema(object properties, params string[] required) =>
        new Dictionary<string, object> { ["type"] = "object", ["properties"] = properties, ["required"] = required, ["additionalProperties"] = false };
}
