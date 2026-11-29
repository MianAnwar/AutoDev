using AutoDev.Evals.Bench;

namespace AutoDev.Evals.Graders;

/// <summary>Citations must name files that exist at the base SHA (release gate: 0 invented citations).</summary>
public sealed class InventedCitationGrader : IGrader
{
    public string Name => "invented_citations";

    public GradeResult Grade(BenchItem item)
    {
        if (item.Candidate is null || item.Candidate.Suspects.Count == 0) return new(Name, null, "no citations");
        var files = item.Gold.RepoFiles.ToHashSet(StringComparer.Ordinal);
        int invented = item.Candidate.Suspects.Count(s => !files.Contains(s.Path));
        return new(Name, invented, $"{invented} of {item.Candidate.Suspects.Count} citations name missing files");
    }
}
