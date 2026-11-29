using AutoDev.Evals.Bench;

namespace AutoDev.Evals.Graders;

/// <summary>Resolve rate with hidden tests (Implementer gate: pass@1 at least 0.50): every hidden test must pass.</summary>
// TODO(spec §11.6): live runs execute the hidden tests in a verify sandbox at the base SHA plus the changeset;
// this runner grades recorded results only.
public sealed class HiddenTestGrader : IGrader
{
    public string Name => "resolved_with_hidden_tests";

    public GradeResult Grade(BenchItem item)
    {
        if (item.Candidate is null || item.Gold.HiddenTests.Count == 0) return new(Name, null, "not applicable");
        int passed = item.Gold.HiddenTests.Count(t => item.Candidate.HiddenTestResults.TryGetValue(t, out bool ok) && ok);
        return new(Name, passed == item.Gold.HiddenTests.Count ? 1 : 0, $"{passed}/{item.Gold.HiddenTests.Count} hidden tests pass");
    }
}
