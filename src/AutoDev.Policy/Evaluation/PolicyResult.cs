namespace AutoDev.Policy.Evaluation;

/// <summary>The value a pure policy function returns, with the reason trace that produced it.</summary>
public sealed record PolicyResult<T>(T Value, IReadOnlyList<ReasonStep> Trace);
