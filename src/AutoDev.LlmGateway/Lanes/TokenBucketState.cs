namespace AutoDev.LlmGateway.Lanes;

/// <summary>Tokens left in a bucket at a point in time.</summary>
public sealed record TokenBucketState(double Tokens, DateTimeOffset UpdatedAt);
