using AutoDev.Policy.Evaluation;

namespace AutoDev.Agents.Pep;

/// <summary>What the PEP checks one agent run's tool calls against (spec Sections 5.3 and 5.4).</summary>
/// <param name="AllowedTools">The agent's allowlist from <c>tool-policy.yaml</c>.</param>
/// <param name="WritableGlobs">Fixed writable globs (Reproducer: <c>tests/**</c>).</param>
/// <param name="WritableFiles">The Implementer's approved scope plus declared new files; tests are always writable for it.</param>
public sealed record PepContext(
    string AgentName,
    IReadOnlyList<string> AllowedTools,
    PathPolicy Paths,
    IReadOnlyList<string> WritableGlobs,
    IReadOnlyList<string> WritableFiles,
    bool TestsWritable,
    IReadOnlyList<string> PlannedDependencies,
    IReadOnlyList<ExpectedTestChange> ExpectedTestChanges,
    bool MirrorEgressAllowed)
{
    /// <summary>
    /// The writable scope of a re-acquired sandbox (<c>SandboxRequest.WritableScope</c>, Section 5.3): the fixed globs,
    /// plus the approved files and the test globs when tests are writable. Empty for read-only agents (the mode's default).
    /// </summary>
    public IReadOnlyList<string> SandboxWritableScope() =>
        [.. WritableGlobs.Concat(WritableFiles).Concat(TestsWritable ? Paths.TestGlobs : []).Distinct(StringComparer.Ordinal)];
}
