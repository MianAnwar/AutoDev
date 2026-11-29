namespace AutoDev.Agents.Pep;

/// <summary>Allow, or deny with a reason code and guidance returned to the model as a tool error.</summary>
/// <param name="Argv">
/// For an allowed <c>run_command</c>: the argv to execute when it differs from the model's, for example with the
/// PHI-fixture exclusions appended (finding HYG-1). The transcript keeps the model's own call.
/// </param>
public sealed record PepDecision(bool Allowed, string? Reason, string? Guidance, IReadOnlyList<string>? Argv = null)
{
    public static PepDecision Allow { get; } = new(true, null, null);

    public static PepDecision Deny(string reason, string guidance) => new(false, reason, guidance);

    /// <summary>Allows the call, executing <paramref name="argv"/> in place of the model's argv.</summary>
    public static PepDecision AllowArgv(IReadOnlyList<string> argv) => new(true, null, null, argv);
}
