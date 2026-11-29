using System.Net;
using Anthropic.Models.Messages;
using AutoDev.Activities.LlmSteps;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts;
using AutoDev.Contracts.Model;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Tests.ErrorMapping;

/// <summary>Spec Section 11.6: recorded Claude API responses through a stub HTTP handler and the official SDK 13.12.0.</summary>
public sealed class ClaudeErrorMappingTests
{
    internal static AnthropicLlmClient Client(RecordedResponses responses) =>
        new(AnthropicLlmClient.CreateSdkClient(new LlmOptions { MaxRetries = 0, GatewayUrl = new Uri("http://llm-gateway.test") }, new HttpClient(responses)));

    internal static async Task<LlmCallException> CallAsync(RecordedResponses responses, bool stream = false)
    {
        var request = new MessageCreateParams { Model = "claude-opus-5-5", MaxTokens = 64, Messages = [new UserMessageParam { Content = "synthetic" }] };
        var options = new LlmCallOptions("AD-2026-004211/verify/a1/ci-triage", stream, TimeSpan.FromSeconds(30), LlmLane.P1, "AD-2026-004211", "ci-triage");
        return await Assert.ThrowsAsync<LlmCallException>(() => Client(responses).CreateMessageAsync(request, options, CancellationToken.None));
    }

    [Fact]
    public async Task SpendLimit429IsNonRetryableSpendLimit()
    {
        LlmCallException failure = await CallAsync(new RecordedResponses().Then("spend-limit-429.json"));
        ApplicationFailureException temporal = ClaudeFailures.ToApplicationFailure(failure);
        Assert.Equal(LlmFailureKind.SpendLimit, failure.Kind);
        Assert.Equal(ErrorTypes.SpendLimit, temporal.ErrorType);
        Assert.True(temporal.NonRetryable);
        Assert.Equal("req_fixture_spend", failure.RequestId);
        Assert.DoesNotContain("spend limit.", temporal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SpendLimitOnAStreamIsNonRetryableSpendLimit()
    {
        LlmCallException failure = await CallAsync(new RecordedResponses().Then("spend-limit-429.json"), stream: true);
        Assert.Equal(ErrorTypes.SpendLimit, ClaudeFailures.ToApplicationFailure(failure).ErrorType);
    }

    [Fact]
    public async Task A429WithoutCodeOrRetryAfterCountsAsSpendLimit()
    {
        LlmCallException failure = await CallAsync(new RecordedResponses().Then("spend-limit-no-code-429.json"));
        Assert.Equal(LlmFailureKind.SpendLimit, failure.Kind);
    }

    [Fact]
    public async Task Ordinary429IsRetryableRateLimitedWithRetryAfter()
    {
        LlmCallException failure = await CallAsync(new RecordedResponses().Then("rate-limit-429.json"));
        ApplicationFailureException temporal = ClaudeFailures.ToApplicationFailure(failure);
        Assert.Equal(ErrorTypes.RateLimited, temporal.ErrorType);
        Assert.False(temporal.NonRetryable);
        Assert.Equal(TimeSpan.FromSeconds(45), failure.RetryAfter);
        Assert.Equal(TimeSpan.FromSeconds(45), temporal.NextRetryDelay);
    }

    [Fact]
    public async Task ShortRetryAfterIsRaisedToThirtySeconds()
    {
        LlmCallException failure = await CallAsync(new RecordedResponses().Then("rate-limit-short-429.json"));
        Assert.Equal(TimeSpan.FromSeconds(30), ClaudeFailures.ToApplicationFailure(failure).NextRetryDelay);
    }

    [Theory]
    [InlineData("bad-request-400.json", ErrorTypes.BadRequest)]
    [InlineData("unauthorized-401.json", ErrorTypes.AnthropicUnauthorized)]
    [InlineData("forbidden-403.json", ErrorTypes.AnthropicForbidden)]
    [InlineData("not-found-404.json", ErrorTypes.AnthropicNotFound)]
    [InlineData("too-large-413.json", ErrorTypes.AnthropicContentTooLarge)]
    [InlineData("unprocessable-422.json", ErrorTypes.AnthropicUnprocessableEntity)]
    public async Task ClientErrorsAreNonRetryable(string fixture, string errorType)
    {
        ApplicationFailureException temporal = ClaudeFailures.ToApplicationFailure(await CallAsync(new RecordedResponses().Then(fixture)));
        Assert.Equal(errorType, temporal.ErrorType);
        Assert.True(temporal.NonRetryable);
    }

    [Theory]
    [InlineData("server-error-500.json")]
    [InlineData("overloaded-529.json")]
    public async Task ServerErrorsStayRetryable(string fixture)
    {
        LlmCallException failure = await CallAsync(new RecordedResponses().Then(fixture));
        Assert.Equal(LlmFailureKind.Transient, failure.Kind);
        Assert.False(ClaudeFailures.ToApplicationFailure(failure).NonRetryable);
    }

    [Fact]
    public async Task NetworkErrorsStayRetryable()
    {
        LlmCallException failure = await CallAsync(new RecordedResponses().ThenNetworkError());
        Assert.Equal(LlmFailureKind.Transient, failure.Kind);
        Assert.False(ClaudeFailures.ToApplicationFailure(failure).NonRetryable);
    }

    [Fact]
    public async Task GatewayLaneRejectionIsARateLimitNotASpendLimit()
    {
        // The gateway rejects with 429 plus retry-after (AdmissionMiddleware), so workers retry instead of parking.
        var responses = new RecordedResponses().Then(HttpStatusCode.TooManyRequests,
            """{"type":"error","error":{"type":"rate_limit_error","message":"AutoDev gateway lane budget exhausted"}}""", ("retry-after", "7"));
        LlmCallException failure = await CallAsync(responses);
        Assert.Equal(LlmFailureKind.RateLimited, failure.Kind);
        Assert.Equal(TimeSpan.FromSeconds(30), ClaudeFailures.ToApplicationFailure(failure).NextRetryDelay);
    }

    [Fact]
    public async Task RequestsCarryLaneAndCaseHeadersAndNoRealKey()
    {
        var responses = new RecordedResponses().Then("ci-triage-ok-200.json");
        var request = new MessageCreateParams { Model = "claude-opus-5-5", MaxTokens = 64, Messages = [new UserMessageParam { Content = "synthetic" }] };
        await Client(responses).CreateMessageAsync(request, new LlmCallOptions("c", false, null, LlmLane.P0, "AD-2026-004211", "ci-triage"), CancellationToken.None);
        HttpRequestMessage sent = responses.Requests.Single();
        Assert.Equal("P0", sent.Headers.GetValues(AnthropicLlmClient.LaneHeader).Single());
        Assert.Equal("AD-2026-004211", sent.Headers.GetValues(AnthropicLlmClient.CaseHeader).Single());
        // Workers hold no key: the SDK sends only the placeholder, which the gateway strips before injecting the workspace key.
        string credential = sent.Headers.TryGetValues("x-api-key", out var apiKey) ? apiKey.Single() : sent.Headers.Authorization!.ToString();
        Assert.EndsWith(AnthropicLlmClient.GatewayCredentialPlaceholder, credential, StringComparison.Ordinal);
    }
}
