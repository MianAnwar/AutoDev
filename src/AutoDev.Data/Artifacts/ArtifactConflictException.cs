namespace AutoDev.Data.Artifacts;

/// <summary>A write-once location already holds different content (for example a second attempt manifest).</summary>
public sealed class ArtifactConflictException(string location) : Exception($"{location} already holds different content");
