using System.Text;
using AutoDev.Contracts.Catalog;

namespace AutoDev.Contracts.Tests.Catalog;

/// <summary>
/// The activity table in src/AutoDev.Contracts/CATALOG.md is generated from the contracts and kept as a golden file.
/// Run with AUTODEV_UPDATE_CATALOG=1 to rewrite it after an additive contract change.
/// </summary>
public sealed class CatalogMarkdownTests
{
    private const string Begin = "<!-- BEGIN GENERATED ACTIVITY TABLE -->";
    private const string End = "<!-- END GENERATED ACTIVITY TABLE -->";

    [Fact]
    public void Catalog_markdown_activity_table_matches_the_contracts()
    {
        string path = Path.Combine(RepoRoot(), "src", "AutoDev.Contracts", "CATALOG.md");
        string text = File.ReadAllText(path);
        int start = text.IndexOf(Begin, StringComparison.Ordinal);
        int end = text.IndexOf(End, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "CATALOG.md must contain the generated-table markers");

        string expected = Begin + "\n" + Table() + End;
        string actual = text[start..(end + End.Length)];
        if (actual != expected && Environment.GetEnvironmentVariable("AUTODEV_UPDATE_CATALOG") == "1")
        {
            File.WriteAllText(path, text[..start] + expected + text[(end + End.Length)..]);
            return;
        }
        Assert.Equal(expected, actual);
    }

    private static string Table()
    {
        var md = new StringBuilder();
        md.Append("| Activity | Interface | Task queue | Input -> output | Options | Idempotency | Implemented by |\n");
        md.Append("|---|---|---|---|---|---|---|\n");
        foreach (ActivityDescriptor a in ActivityCatalog.All)
        {
            string output = a.OutputType == typeof(void) ? "(none)" : TypeName(a.OutputType);
            md.Append($"| `{a.Name}` | `{a.Interface.Name}` | `{a.TaskQueue}` | `{TypeName(a.InputType)}` -> `{output}` | `{a.OptionsName}` | {a.Idempotency.Replace("|", "\\|")} | {a.ImplementedBy} |\n");
        }
        return md.ToString();
    }

    private static string TypeName(Type type) => type.IsGenericType
        ? $"{type.Name[..type.Name.IndexOf('`')]}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>"
        : type.Name;

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AutoDev.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("AutoDev.sln not found above the test output");
    }
}
