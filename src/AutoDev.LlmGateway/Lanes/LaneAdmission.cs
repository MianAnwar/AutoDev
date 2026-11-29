using AutoDev.Contracts.Model;

namespace AutoDev.LlmGateway.Lanes;

/// <summary>
/// Priority-lane admission (spec Section 10.3). Each request takes its estimated uncached input from the bucket of
/// its lane's workspace and model, waiting up to the lane's budget (P0 2 s, P1 30 s, P2 60 s). P2 is shared
/// round-robin by case: one case may take at most its share of the bucket per minute. P3 never waits and is admitted
/// only while at least half the bucket stays free (below 50% utilization).
/// </summary>
// TODO(spec §10.3): correct buckets from each response's Usage and calibrate from the rate-limit response headers.
public sealed class LaneAdmission(ITokenBucketStore buckets, TimeProvider time)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _activeCases = new(StringComparer.Ordinal);

    /// <summary>Admits or rejects one request.</summary>
    public async Task<AdmissionDecision> AdmitAsync(LlmLane lane, string workspace, string model, string? caseId, long estimatedTokens, long capacityPerMinute, CancellationToken ct)
    {
        DateTimeOffset started = time.GetUtcNow();
        TimeSpan budget = LaneRules.WaitBudget(lane);
        long floor = lane == LlmLane.P3 ? (long)(capacityPerMinute * LaneRules.P3MinimumFill) : 0;
        string key = $"{workspace}:{model}";
        while (true)
        {
            DateTimeOffset now = time.GetUtcNow();
            TimeSpan waited = now - started;
            TokenBucketResult take;
            string reason = lane == LlmLane.P3 ? "utilization" : "bucket";
            if (lane == LlmLane.P2 && caseId is not null)
            {
                long share = Math.Max(1, capacityPerMinute / ActiveCases(caseId, now));
                take = await buckets.TryTakeAsync($"{key}:case:{caseId}", estimatedTokens, share, 0, now, ct);
                reason = "fair_share";
                if (take.Granted)
                {
                    take = await buckets.TryTakeAsync(key, estimatedTokens, capacityPerMinute, 0, now, ct);
                    reason = "bucket";
                }
            }
            else
            {
                take = await buckets.TryTakeAsync(key, estimatedTokens, capacityPerMinute, floor, now, ct);
            }
            if (take.Granted) return new AdmissionDecision(true, TimeSpan.Zero, "admitted", waited);
            if (waited + take.RetryAfter > budget) return new AdmissionDecision(false, take.RetryAfter, reason, waited);
            await Task.Delay(take.RetryAfter, time, ct);
        }
    }

    // Cases seen in the last minute share P2 equally.
    private int ActiveCases(string caseId, DateTimeOffset now)
    {
        lock (_gate)
        {
            _activeCases[caseId] = now;
            foreach (string stale in _activeCases.Where(c => now - c.Value > TimeSpan.FromMinutes(1)).Select(c => c.Key).ToList()) _activeCases.Remove(stale);
            return _activeCases.Count;
        }
    }
}
