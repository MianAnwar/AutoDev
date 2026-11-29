namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>Usage numbers of a canned response.</summary>
public sealed record FakeUsage(long Input = 1_000, long Output = 200, long CacheRead = 0, long CacheWrite5m = 0, long CacheWrite1h = 0);
