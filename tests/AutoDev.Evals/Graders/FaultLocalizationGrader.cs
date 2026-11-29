using AutoDev.Evals.Bench;

namespace AutoDev.Evals.Graders;

/// <summary>Fault-localization recall@5 (Investigator release gate: at least 0.70, spec Section 5.3).</summary>
public sealed class FaultLocalizationGrader : IGrader
{
    public string Name => "fault_localization_recall_at_5";

    public GradeResult Grade(BenchItem item)
    {
        if (item.Kind != "bug" || item.Candidate is null || item.Gold.FaultFiles.Count == 0) return new(Name, null, "not applicable");
        var top = item.Candidate.Suspects.Take(5).Select(s => s.Path).ToHashSet(StringComparer.Ordinal);
        int found = item.Gold.FaultFiles.Count(top.Contains);
        return new(Name, (double)found / item.Gold.FaultFiles.Count, $"{found}/{item.Gold.FaultFiles.Count} fault files in the top 5");
    }
}
