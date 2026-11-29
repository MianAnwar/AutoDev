namespace AutoDev.LlmGateway.Lanes;

/// <summary>Whether a take was granted, how long until it would be, the new state and the fill ratio (0 to 1).</summary>
public sealed record TokenBucketResult(bool Granted, TimeSpan RetryAfter, TokenBucketState State, double Fill);
