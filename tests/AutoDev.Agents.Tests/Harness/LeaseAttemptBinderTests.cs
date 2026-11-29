using System.Net;
using System.Net.Http.Json;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Agents.Harness;
using AutoDev.Agents.Sandbox;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Model;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Tests.Harness;

/// <summary>
/// The Production binder (spec Section 5.4 Resume): a retried attempt calls the sandbox controller's
/// <c>POST /internal/sandboxes/reacquire</c> with the Contracts DTOs, keeps the controller's refusal and error types,
/// and never uses a lease bound to another attempt. The controller here is a stub on the HTTP handler.
/// </summary>
public sealed class LeaseAttemptBinderTests
{
    private static readonly SandboxLease Previous = HarnessFixture.Input(AgentKind.Implementer).Sandbox;
    private static readonly SandboxLease Rebuilt = Previous with { SandboxId = "sbx-2", Endpoint = "https://sbx-2.sandbox.test", Attempt = 2 };
    private readonly HarnessFixture _f = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SandboxReacquireRequest Request(int newAttempt = 2, SandboxLease? previous = null) =>
        new(TestWorld.Scope(PhaseKind.Implement), HarnessFixture.RunId, previous ?? Previous, newAttempt, TestWorld.Pin,
            new ArtifactRef("art_patch", "ab", "agent.workspace_patch"), AllowMirrorEgress: false)
        {
            WritableScope = [HarnessFixture.Service, "tests/**"],
        };

    private static HttpResponseMessage Json(HttpStatusCode status, object body) => new(status) { Content = JsonContent.Create(body) };

    private static LeaseAttemptBinder Binder(FakeController controller) =>
        new(new HttpClient(controller) { BaseAddress = new Uri("https://sandbox-controller.test") });

    [Fact]
    public async Task ARetriedAttemptPostsTheContractRequestAndUsesTheReturnedLease()
    {
        var controller = new FakeController(_ => Json(HttpStatusCode.OK, new SandboxReacquireResponse(Rebuilt)));
        using LeaseAttemptBinder binder = Binder(controller);

        SandboxLease lease = await binder.BindAsync(Request(), Ct);

        Assert.Equal(Rebuilt, lease);
        (HttpMethod method, string path, SandboxReacquireRequest sent) = Assert.Single(controller.Calls);
        Assert.Equal((HttpMethod.Post, SandboxAttemptApi.ReacquirePath), (method, path));
        Assert.Equal((HarnessFixture.RunId, Previous, 2, TestWorld.Pin), (sent.AgentRunId, sent.PreviousLease, sent.NewAttempt, sent.Pin));
        Assert.Equal(TestWorld.Scope(PhaseKind.Implement), sent.Scope);
        Assert.Equal("art_patch", sent.PatchRef!.Id);
        Assert.Equal([HarnessFixture.Service, "tests/**"], sent.WritableScope);
    }

    [Fact]
    public async Task AnAttemptTheLeaseAlreadyServesNeverCallsTheController()
    {
        var controller = new FakeController(_ => throw new InvalidOperationException("no call expected"));
        using LeaseAttemptBinder binder = Binder(controller);

        Assert.Equal(Previous, await binder.BindAsync(Request(newAttempt: 1), Ct));
        Assert.Empty(controller.Calls);
    }

    [Fact]
    public async Task AnOlderAttemptIsRefusedBeforeAnyCall()
    {
        var controller = new FakeController(_ => throw new InvalidOperationException("no call expected"));
        using LeaseAttemptBinder binder = Binder(controller);

        await Assert.ThrowsAsync<StaleAttemptException>(() => binder.BindAsync(Request(newAttempt: 2, previous: Previous with { Attempt = 3 }), Ct));
        Assert.Empty(controller.Calls);
    }

    [Fact]
    public async Task TheControllerRefusingAStaleAttemptThrowsStaleAttempt()
    {
        using LeaseAttemptBinder binder = Binder(new FakeController(_ => Json(HttpStatusCode.Conflict, new { code = SandboxAttemptApi.StaleAttempt })));

        await Assert.ThrowsAsync<StaleAttemptException>(() => binder.BindAsync(Request(), Ct));
    }

    [Fact]
    public async Task ARunMismatchIsANonRetryableBadRequest()
    {
        using LeaseAttemptBinder binder = Binder(new FakeController(_ => Json(HttpStatusCode.Conflict, new { code = SandboxAttemptApi.RunMismatch })));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => binder.BindAsync(Request(), Ct));
        Assert.Equal((ErrorTypes.BadRequest, true), (failure.ErrorType, failure.NonRetryable));
    }

    [Theory]
    [InlineData(HttpStatusCode.UnprocessableEntity, ErrorTypes.PatchConflict, true)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ErrorTypes.RestoreFailed, false)]
    public async Task AFailedRebuildKeepsTheControllersErrorType(HttpStatusCode status, string errorType, bool nonRetryable)
    {
        using LeaseAttemptBinder binder = Binder(new FakeController(_ => Json(status, new { errorType, nonRetryable })));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => binder.BindAsync(Request(), Ct));
        Assert.Equal((errorType, nonRetryable), (failure.ErrorType, failure.NonRetryable));
    }

    [Fact]
    public async Task ARefusedCallerIsNonRetryableAndAnOutageIsRetryable()
    {
        using LeaseAttemptBinder refused = Binder(new FakeController(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        using LeaseAttemptBinder down = Binder(new FakeController(_ => new HttpResponseMessage(HttpStatusCode.BadGateway)));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => refused.BindAsync(Request(), Ct));
        Assert.Equal((ErrorTypes.BadRequest, true), (failure.ErrorType, failure.NonRetryable));
        await Assert.ThrowsAsync<HttpRequestException>(() => down.BindAsync(Request(), Ct));
    }

    [Fact]
    public async Task ALeaseBoundToAnotherAttemptIsRejected()
    {
        using LeaseAttemptBinder binder = Binder(new FakeController(_ => Json(HttpStatusCode.OK, new SandboxReacquireResponse(Rebuilt with { Attempt = 3 }))));

        await Assert.ThrowsAsync<InvalidDataException>(() => binder.BindAsync(Request(), Ct));
    }

    [Fact]
    public async Task TheHarnessFailsAStaleAttemptAsNonRetryableBeforeAnyModelCall()
    {
        var controller = new FakeController(_ => Json(HttpStatusCode.Conflict, new { code = SandboxAttemptApi.StaleAttempt }));
        using LeaseAttemptBinder binder = Binder(controller);
        AgentRunInput input = HarnessFixture.Input(AgentKind.Investigator);

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() =>
            _f.Harness(binder).RunAsync(HarnessFixture.Request(input, attempt: 2), _f.Sandbox, new SandboxCallContexts(TestWorld.RunTokenKey), _ => { }, Ct));

        Assert.Equal((ErrorTypes.StaleAttempt, true), (failure.ErrorType, failure.NonRetryable));
        Assert.Single(controller.Calls);
        Assert.Empty(_f.World.Llm.Calls);
    }

    [Fact]
    public async Task ARetriedAttemptContinuesOnTheLeaseTheControllerReturned()
    {
        AgentRunInput input = HarnessFixture.Input(AgentKind.Investigator);
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "read_file", new { path = HarnessFixture.Service, startLine = 1, endLine = 4 }))
            .EnqueueFailure(new LlmCallException(LlmFailureKind.RateLimited, ErrorTypes.RateLimited, TimeSpan.FromSeconds(30), 429, null, null));
        await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(input)));

        // The stub controller rebuilds a fresh pod for attempt 2, as SandboxLifecycle does, and returns its lease.
        InMemorySandbox fresh = HarnessFixture.BaseSandbox();
        SandboxLease rebuilt = input.Sandbox with { SandboxId = "sbx-2", Endpoint = "https://sbx-2.sandbox.test", Attempt = 2 };
        var controller = new FakeController(request =>
        {
            fresh.Bind(rebuilt.SandboxId, request.AgentRunId, request.NewAttempt);
            return Json(HttpStatusCode.OK, new SandboxReacquireResponse(rebuilt));
        });
        using LeaseAttemptBinder binder = Binder(controller);
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t2", "submit_investigation", HarnessFixture.Investigation()));

        HarnessOutcome outcome = await _f.Harness(binder).RunAsync(HarnessFixture.Request(input, attempt: 2), fresh,
            new SandboxCallContexts(TestWorld.RunTokenKey), _ => { }, Ct);

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal(rebuilt, outcome.Sandbox);
        SandboxReacquireRequest sent = Assert.Single(controller.Calls).Body;
        Assert.Equal((input.Sandbox, 2), (sent.PreviousLease, sent.NewAttempt));
        Assert.Null(sent.PatchRef);
    }

    /// <summary>The controller's attempt API on the HTTP handler: records each call and answers with <c>answer</c>.</summary>
    private sealed class FakeController(Func<SandboxReacquireRequest, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Path, SandboxReacquireRequest Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            SandboxReacquireRequest body = (await request.Content!.ReadFromJsonAsync<SandboxReacquireRequest>(cancellationToken))!;
            Calls.Add((request.Method, request.RequestUri!.AbsolutePath, body));
            return answer(body);
        }
    }
}
