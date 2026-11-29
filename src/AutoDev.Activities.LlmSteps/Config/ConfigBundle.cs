namespace AutoDev.Activities.LlmSteps.Config;

/// <summary>
/// A loaded <c>autodev-config</c> release (spec Sections 5.1 and 8.10): every step and agent bundle, plus the per-repo
/// guides from <c>repos/{owner}/{name}/guide.md</c>, which are trusted configuration (never read from the target repo).
/// </summary>
public sealed record ConfigBundle(
    string Version,
    IReadOnlyDictionary<string, StepBundle> Steps,
    IReadOnlyDictionary<string, AgentBundle> Agents,
    IReadOnlyDictionary<string, string> RepoGuides)
{
    /// <summary>
    /// The step version workflows pass (<c>LlmStepVersions.Pinned</c>, spec Section 4.7): the version this release pins.
    /// Workflows cannot read <c>autodev-config</c>; the manifest records the concrete <see cref="StepBundle.Version"/>.
    /// </summary>
    public const string PinnedVersion = "pinned";

    /// <summary>The step bundle of <paramref name="stepId"/> at <paramref name="version"/> or <see cref="PinnedVersion"/>.</summary>
    // TODO(spec §4.7): resolve "pinned" from the release LlmStepInput.ConfigSnapshot names once workers hold several
    // releases (canaries, Section 8.10); a worker loads one release today.
    public StepBundle Step(string stepId, string version)
    {
        if (!Steps.TryGetValue(stepId, out StepBundle? step)) throw new KeyNotFoundException($"Step {stepId} is not in the registry");
        if (version != PinnedVersion && !string.Equals(step.Version, version, StringComparison.Ordinal))
            throw new InvalidOperationException($"Step {stepId} is at version {step.Version}, not {version}");
        return step;
    }

    /// <summary>The agent bundle named <paramref name="agentName"/>.</summary>
    public AgentBundle Agent(string agentName) =>
        Agents.TryGetValue(agentName, out AgentBundle? agent) ? agent : throw new KeyNotFoundException($"Agent {agentName} is not in the registry");

    /// <summary>The repo guide of <c>owner/name</c>, or null.</summary>
    public string? RepoGuide(string repo) => RepoGuides.TryGetValue(repo, out string? guide) ? guide : null;
}
