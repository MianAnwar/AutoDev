namespace AutoDev.Evals.Reporting;

/// <summary>One release gate: the aggregate metric against its threshold (spec Sections 5.3 and 11.6).</summary>
public sealed record GateResult(string Metric, string Rule, double? Value, bool Passed);
