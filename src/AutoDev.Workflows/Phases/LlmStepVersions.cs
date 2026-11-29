namespace AutoDev.Workflows.Phases;

/// <summary>Step bundle versions passed to <c>RunLlmStep</c>.</summary>
public static class LlmStepVersions
{
    /// <summary>
    /// The version pinned by the phase's config snapshot. Workflows cannot read <c>autodev-config</c>, so the LLM-step
    /// activity resolves this marker (<c>ConfigBundle.PinnedVersion</c> in AutoDev.Activities.LlmSteps, the same literal) to
    /// the concrete bundle version and records that version in the manifest.
    /// </summary>
    public const string Pinned = "pinned";
}
