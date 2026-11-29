namespace AutoDev.Activities.Integrations.Artifacts;

/// <summary>Options of <see cref="ArtifactFactsActivities"/>, bound from <c>AutoDev:ArtifactFacts</c> (spec Sections 5.2 and 10.10).</summary>
public sealed class ArtifactFactsOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:ArtifactFacts";

    /// <summary>
    /// The pre-flight estimate shown on the approval card, in USD. Section 10.10 gives about $6.50 for an average
    /// draft-PR case.
    /// </summary>
    public decimal DraftPrEstimateUsd { get; set; } = 6.50m;
}
