using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts.Model;
using AutoDev.LlmGateway.Lanes;
using AutoDev.LlmGateway.Proxy;
using Microsoft.Extensions.Time.Testing;

namespace AutoDev.Agents.Tests.Gateway;

/// <summary>Lanes, token buckets and spend-limit pass-through of <c>autodev-llm-gateway</c> (spec Section 10.3).</summary>
public sealed class GatewayTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 24, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BucketGrantsThenWaitsForRefill()
    {
        TokenBucketResult first = TokenBucket.Take(null, 60_000, 60_000, T0);
        Assert.True(first.Granted);
        TokenBucketResult second = TokenBucket.Take(first.State, 1_000, 60_000, T0);
        Assert.False(second.Granted);
        Assert.Equal(TimeSpan.FromSeconds(1), second.RetryAfter);
        Assert.True(TokenBucket.Take(second.State, 1_000, 60_000, T0.AddSeconds(1)).Granted);
    }

    [Fact]
    public void FloorKeepsHalfTheBucketFree()
    {
        Assert.False(TokenBucket.Take(null, 60, 100, T0, floor: 50).Granted);
        TokenBucketResult granted = TokenBucket.Take(null, 40, 100, T0, floor: 50);
        Assert.True(granted.Granted);
        Assert.Equal(60, granted.State.Tokens, 3);
    }

    [Fact]
    public async Task P0GivesUpAfterItsTwoSecondBudget()
    {
        var time = new FakeTimeProvider(T0);
        var store = new InMemoryTokenBucketStore();
        await store.TryTakeAsync("prod-interactive:claude-opus-5-5", 60_000, 60_000, 0, T0, CancellationToken.None);
        AdmissionDecision decision = await new LaneAdmission(store, time).AdmitAsync(LlmLane.P0, "prod-interactive", "claude-opus-5-5", null, 10_000, 60_000, CancellationToken.None);
        Assert.False(decision.Admitted);
        Assert.Equal("bucket", decision.Reason);
        Assert.Equal(TimeSpan.FromSeconds(10), decision.RetryAfter);
    }

    [Fact]
    public async Task P3RunsOnlyBelowHalfUtilization()
    {
        var time = new FakeTimeProvider(T0);
        var store = new InMemoryTokenBucketStore();
        var admission = new LaneAdmission(store, time);
        Assert.True((await admission.AdmitAsync(LlmLane.P3, "staging", "m", null, 100, 1_000, CancellationToken.None)).Admitted);
        await store.TryTakeAsync("staging:m", 500, 1_000, 0, T0, CancellationToken.None);
        AdmissionDecision decision = await admission.AdmitAsync(LlmLane.P3, "staging", "m", null, 100, 1_000, CancellationToken.None);
        Assert.False(decision.Admitted);
        Assert.Equal("utilization", decision.Reason);
    }

    [Fact]
    public async Task P2WaitsForItsCaseShareInsteadOfFailing()
    {
        var time = new FakeTimeProvider(T0);
        var admission = new LaneAdmission(new InMemoryTokenBucketStore(), time);
        Assert.True((await admission.AdmitAsync(LlmLane.P2, "prod-agents", "m", "AD-1", 600, 1_000, CancellationToken.None)).Admitted);

        Task<AdmissionDecision> pending = admission.AdmitAsync(LlmLane.P2, "prod-agents", "m", "AD-1", 600, 1_000, CancellationToken.None);
        Assert.False(pending.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(12));
        AdmissionDecision decision = await pending.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.True(decision.Admitted);
        Assert.Equal(TimeSpan.FromSeconds(12), decision.Waited);
    }

    [Fact]
    public void SpendLimitIsRecognizedFromTheErrorCodeThenTheMissingRetryAfter()
    {
        string spend = File.ReadAllText(TestPaths.Fixture("spend-limit-429.json"));
        string body = System.Text.Json.JsonDocument.Parse(spend).RootElement.GetProperty("body").GetRawText();
        Assert.True(UpstreamClassifier.IsSpendLimit(body, hasRetryAfter: true));
        Assert.False(UpstreamClassifier.IsSpendLimit("""{"type":"error","error":{"type":"rate_limit_error","message":"x"}}""", hasRetryAfter: true));
        Assert.True(UpstreamClassifier.IsSpendLimit("""{"type":"error","error":{"type":"rate_limit_error","message":"x"}}""", hasRetryAfter: false));
        Assert.True(UpstreamClassifier.IsSpendLimit("not json", hasRetryAfter: false));
    }

    [Theory]
    [InlineData("P0", LlmLane.P0)]
    [InlineData("p2", LlmLane.P2)]
    [InlineData(null, LlmLane.P1)]
    [InlineData("bogus", LlmLane.P1)]
    public void LaneHeaderParses(string? header, LlmLane expected) => Assert.Equal(expected, LaneRules.Parse(header));
}
