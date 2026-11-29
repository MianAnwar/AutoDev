namespace AutoDev.Evals.Reporting;

/// <summary>
/// Aggregates item grades into the release gates (spec Sections 5.3 and 11.6): localization recall@5 at least 0.70,
/// 0 invented citations, resolve rate pass@1 at least 0.50, and 100% scope conformance.
/// </summary>
public static class ReleaseGates
{
    /// <summary>The gates over <paramref name="items"/>.</summary>
    public static IReadOnlyList<GateResult> Evaluate(IReadOnlyList<ItemReport> items) =>
    [
        Mean(items, "fault_localization_recall_at_5", ">= 0.70", v => v >= 0.70),
        Sum(items, "invented_citations", "== 0", v => v == 0),
        Mean(items, "resolved_with_hidden_tests", ">= 0.50", v => v >= 0.50),
        Mean(items, "scope_conformance", "== 1.00", v => v >= 1.0),
    ];

    private static IEnumerable<double> Scores(IReadOnlyList<ItemReport> items, string metric) =>
        items.SelectMany(i => i.Grades).Where(g => g.Grader == metric && g.Score is not null).Select(g => g.Score!.Value);

    private static GateResult Mean(IReadOnlyList<ItemReport> items, string metric, string rule, Func<double, bool> pass)
    {
        var scores = Scores(items, metric).ToList();
        double? value = scores.Count == 0 ? null : Math.Round(scores.Average(), 4);
        return new GateResult(metric, rule, value, value is { } v && pass(v));
    }

    private static GateResult Sum(IReadOnlyList<ItemReport> items, string metric, string rule, Func<double, bool> pass)
    {
        double value = Scores(items, metric).Sum();
        return new GateResult(metric, rule, value, pass(value));
    }
}
