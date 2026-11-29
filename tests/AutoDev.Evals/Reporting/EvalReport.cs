namespace AutoDev.Evals.Reporting;

/// <summary>A AutoDev-Bench run: per-item grades, aggregate gates and whether the LLM judge ran.</summary>
public sealed record EvalReport(DateTimeOffset RunAt, string BenchDirectory, string PolicyVersion, bool LlmJudge, IReadOnlyList<ItemReport> Items, IReadOnlyList<GateResult> Gates)
{
    /// <summary>True when every gate passed.</summary>
    public bool Passed => Gates.All(g => g.Passed);
}
