namespace AutoDev.Agents.Pep;

/// <summary>An existing assertion the approved option may change (<c>expectedTestChanges[]</c>, spec Section 5.3).</summary>
public sealed record ExpectedTestChange(string Test, string OldExpected, string NewExpected);
