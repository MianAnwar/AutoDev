namespace AutoDev.Policy.Rules;

/// <summary>The tool allowlist of one agent; a wider allowlist needs RAI Board sign-off (spec Section 8.10).</summary>
public sealed class AgentTools
{
    public List<string> Tools { get; set; } = [];

    /// <summary>Fixed writable globs (Reproducer: <c>tests/**</c>); the Implementer's come from the approved scope.</summary>
    public List<string> WritableGlobs { get; set; } = [];
}
