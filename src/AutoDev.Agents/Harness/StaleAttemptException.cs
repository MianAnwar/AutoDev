namespace AutoDev.Agents.Harness;

/// <summary>A newer activity attempt owns the run: <c>sandboxd</c> or the checkpoint store rejected this attempt (spec Section 5.4).</summary>
public sealed class StaleAttemptException(string where) : Exception($"Attempt superseded ({where})");
