namespace AutoDev.ReplayRunner;

/// <summary>The only thing the runner returns: pass or fail plus history IDs (never payloads or failure text).</summary>
public sealed record ReplayReport(bool Passed, int Replayed, IReadOnlyList<string> FailedHistoryIds);
