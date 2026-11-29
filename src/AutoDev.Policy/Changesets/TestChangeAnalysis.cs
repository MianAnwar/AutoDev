namespace AutoDev.Policy.Changesets;

/// <summary>What an edit does to tests and assertions (spec Sections 5.3 and 9.1 test weakening).</summary>
/// <param name="AssertionsModified">Existing assertions whose text changed: <c>assertion_changed</c>, allowed only when the plan lists it.</param>
public sealed record TestChangeAnalysis(int TestsRemoved, int SkipsAdded, int AssertionsRemoved, int AssertionsModified)
{
    /// <summary>Deleted, skipped or emptied tests or assertions.</summary>
    public bool IsWeakening => TestsRemoved > 0 || SkipsAdded > 0 || AssertionsRemoved > 0;
}
