using AutoDev.Contracts.Model;

namespace AutoDev.LlmGateway.Lanes;

/// <summary>Admission rules per lane (spec Section 10.3).</summary>
public static class LaneRules
{
    /// <summary>How long a request may wait for tokens: P0 2 s, P1 30 s, P2 60 s, P3 none.</summary>
    public static TimeSpan WaitBudget(LlmLane lane) => lane switch
    {
        LlmLane.P0 => TimeSpan.FromSeconds(2),
        LlmLane.P1 => TimeSpan.FromSeconds(30),
        LlmLane.P2 => TimeSpan.FromSeconds(60),
        _ => TimeSpan.Zero,
    };

    /// <summary>P3 (shadow replays and evals) is admitted only below 50% utilization, so only while the bucket is more than half full.</summary>
    public const double P3MinimumFill = 0.5;

    /// <summary>Parses the <c>x-autodev-lane</c> header; unknown or missing means P1.</summary>
    public static LlmLane Parse(string? header) => Enum.TryParse(header, ignoreCase: true, out LlmLane lane) ? lane : LlmLane.P1;
}
