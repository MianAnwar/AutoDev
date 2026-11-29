namespace AutoDev.ReplayRunner;

/// <summary>A replay request from CI: one workflow type and how many recent histories to replay (spec Sections 4.8 and 11.6).</summary>
/// <param name="WorkflowType">A type registered by the bundled Workflows assembly, for example <c>CaseWorkflow</c>.</param>
/// <param name="Limit">At most <see cref="MaxLimit"/>; the spec replays about 500 recent histories per type.</param>
public sealed record ReplayRequest(string WorkflowType, int Limit = 500)
{
    /// <summary>The largest batch one request may replay.</summary>
    public const int MaxLimit = 1000;
}
