namespace AutoDev.Agents.Harness;

/// <summary>The projected cost of the next turn, added to the counters before each turn (spec Section 5.4 step 1).</summary>
/// <param name="InputTokens">Projected context of the next request (span-style: cache reads included).</param>
public sealed record TurnEstimate(long InputTokens, decimal Usd, TimeSpan Duration);
