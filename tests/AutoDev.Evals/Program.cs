using AutoDev.Evals;
using AutoDev.Evals.Bench;
using AutoDev.Evals.Reporting;
using AutoDev.Policy;

// AutoDev-Bench runner (spec Section 11.6). Usage:
//   dotnet run --project tests/AutoDev.Evals -- [--bench <dir>] [--policy <dir>] [--out <dir>] [--llm-judge]
// Deterministic graders run first; the LLM judge is off unless --llm-judge and AUTODEV_EVALS_ALLOW_LLM_JUDGE=1.
// Exit code 0 when every release gate passes, 1 when one fails, 2 on a usage or data error.
string Option(string name, string fallback)
{
    int at = Array.IndexOf(args, name);
    return at >= 0 && at + 1 < args.Length ? args[at + 1] : fallback;
}

try
{
    string bench = Option("--bench", Path.Combine(AppContext.BaseDirectory, "bench", "samples"));
    string policyDir = Option("--policy", FindPolicyDirectory());
    string output = Option("--out", Path.Combine(Directory.GetCurrentDirectory(), "eval-out"));
    bool judge = args.Contains("--llm-judge");

    IReadOnlyList<BenchItem> items = BenchLoader.Load(bench);
    EvalReport report = new EvalRunner(PolicyLoader.LoadDirectory(policyDir), TimeProvider.System).Run(bench, items, judge);
    (string json, string markdown) = ReportWriter.Write(report, output);
    Console.WriteLine($"{items.Count} items graded; {(report.Passed ? "all gates pass" : "a gate failed")}. Reports: {json}, {markdown}");
    return report.Passed ? 0 : 1;
}
catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or DirectoryNotFoundException or NotImplementedException)
{
    Console.Error.WriteLine($"{ex.GetType().Name}: {ex.Message}");
    return 2;
}

static string FindPolicyDirectory()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
    {
        string candidate = Path.Combine(dir.FullName, "config", "autodev-policy");
        if (Directory.Exists(candidate)) return candidate;
    }
    throw new DirectoryNotFoundException("Pass --policy <autodev-policy directory>");
}
