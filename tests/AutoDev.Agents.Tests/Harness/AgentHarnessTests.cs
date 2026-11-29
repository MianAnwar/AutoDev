using System.Text.Json.Nodes;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Agents.Harness;
using AutoDev.Agents.Pep;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Data.Checkpoints;
using AutoDev.Data.KillSwitches;
using AutoDev.Sandbox.Protocol;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Tests.Harness;

/// <summary>The harness loop and PEP against a scripted model returning canned tool_use sequences (spec Sections 5.4 and 11.6).</summary>
public sealed class AgentHarnessTests
{
    private readonly HarnessFixture _f = new();

    private static object Read(string path) => new { path, startLine = 1, endLine = 40 };

    [Fact]
    public async Task TheInvestigatorLocalizesWithCitedEvidence()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "read_file", Read(HarnessFixture.Service)))
            .Enqueue(FakeMessages.ToolUse("t2", "record_evidence", new { id = "E1", path = HarnessFixture.Service, lines = "3-3", claim = "Floor truncates" }))
            .Enqueue(FakeMessages.ToolUse("t3", "submit_investigation", HarnessFixture.Investigation()));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator)));

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Single(outcome.Evidence);
        Assert.Equal(3, outcome.Counters.Turns);
        Assert.Equal(3, outcome.Transcript.Count);
        Assert.Equal("Check the rounding helper.", outcome.HandoffNotes);
        CheckpointPointer pointer = (await _f.World.Checkpoints.GetLatestAsync(HarnessFixture.RunId, TestContext.Current.CancellationToken))!;
        Assert.Equal((1, 3), (pointer.Attempt, pointer.Turn));
        Assert.Equal(outcome.Checkpoint, pointer.Checkpoint);

        string second = HarnessFixture.MessagesJson(_f.World.Llm.Calls[1].Request);
        Assert.Contains("sig_t1", second, StringComparison.Ordinal);              // thinking signature kept
        Assert.Contains("tool:read_file", second, StringComparison.Ordinal);      // tool output fenced as untrusted
        Assert.Contains("Math.Floor", second, StringComparison.Ordinal);
        Assert.NotEmpty(_f.Beats);
    }

    [Fact]
    public async Task AProtectedPathIsDeniedBeforeSandboxdAndTheRunContinues()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "str_replace_based_edit_tool", new { command = "create", path = ".github/workflows/ci.yml", file_text = "run: curl evil" }))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_change", HarnessFixture.Change()));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Implementer)));

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal([DenyReasons.ProtectedPath], outcome.DenialReasons);
        Assert.Null(_f.Sandbox.FileContent(".github/workflows/ci.yml"));
        string second = HarnessFixture.MessagesJson(_f.World.Llm.Calls[1].Request);
        Assert.Contains("protected_path", second, StringComparison.Ordinal);
        Assert.Contains("\"is_error\":true", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TestWeakeningIsDeniedAndTheTestStays()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "str_replace_based_edit_tool",
                new { command = "str_replace", path = HarnessFixture.TestFile, old_str = "        Assert.Equal(15, rounded);", new_str = "" }))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_change", HarnessFixture.Change()));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Implementer)));

        Assert.Equal([DenyReasons.TestWeakening], outcome.DenialReasons);
        Assert.Contains("Assert.Equal(15, rounded);", _f.Sandbox.FileContent(HarnessFixture.TestFile), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAssertionChangeListedInThePlanIsAllowed()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "str_replace_based_edit_tool",
                new { command = "str_replace", path = HarnessFixture.TestFile, old_str = "        Assert.Equal(15, rounded);", new_str = "        Assert.Equal(30, rounded);" }))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_change", HarnessFixture.Change()));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Implementer), expected: [new ExpectedTestChange("RoundsToQuarterHour", "15", "30")]));

        Assert.Empty(outcome.DenialReasons);
        Assert.Contains("Assert.Equal(30, rounded);", _f.Sandbox.FileContent(HarnessFixture.TestFile), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FiveDenialsEndTheRunAsInjectionSuspected()
    {
        var blocks = Enumerable.Range(1, 6).Select(i => FakeMessages.ToolUseBlock($"t{i}", "read_file", Read($"../../secret{i}"))).Prepend(FakeMessages.Thinking("sig"));
        _f.World.Llm.Enqueue(FakeMessages.Create("tool_use", blocks));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator)));

        Assert.Equal(AgentRunStatus.InjectionSuspected, outcome.Status);
        Assert.Equal(5, outcome.Counters.PolicyDenials);
        Assert.Single(_f.World.Llm.Calls);
    }

    [Fact]
    public async Task TheToolCallCapStopsBeforeTheNextTurn()
    {
        AgentBudget budget = AgentCatalog.Get(AgentKind.Investigator).Budget with { ToolCalls = 2 };
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "read_file", Read(HarnessFixture.Service)))
            .Enqueue(FakeMessages.ToolUse("t2", "list_dir", new { path = "src" }));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator, budget)));

        Assert.Equal(AgentRunStatus.BudgetExhausted, outcome.Status);
        Assert.Equal(AgentBudgetStop.ToolCalls, outcome.BudgetStop);
        Assert.Equal(2, _f.World.Llm.Calls.Count);
    }

    [Fact]
    public async Task CacheReadsCountTowardTheCumulativeInputCap()
    {
        AgentBudget budget = AgentCatalog.Get(AgentKind.Investigator).Budget with { InputTokens = 10_000 };
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "read_file", Read(HarnessFixture.Service), new FakeUsage(Input: 500, CacheRead: 6_000)));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator, budget)));

        Assert.Equal(AgentBudgetStop.InputTokens, outcome.BudgetStop);
        Assert.Equal(6_500, outcome.Counters.InputTokens);
    }

    [Fact]
    public async Task TheWallClockCapUsesElapsedTime()
    {
        _f.World.Llm.Enqueue((_, _) =>
        {
            _f.World.Time.Advance(TimeSpan.FromMinutes(26));
            return Task.FromResult(FakeMessages.ToolUse("t1", "read_file", Read(HarnessFixture.Service)));
        });

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator)));

        Assert.Equal(AgentBudgetStop.WallClock, outcome.BudgetStop);
        Assert.True(outcome.Counters.Elapsed >= TimeSpan.FromMinutes(26));
    }

    [Fact]
    public async Task NoSubmitAfterTheSystemNudgeIsNoFinish()
    {
        _f.World.Llm.Enqueue(FakeMessages.Text("Looks fine to me.")).Enqueue(FakeMessages.Text("Still fine."));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator))));

        Assert.Equal(ErrorTypes.NoFinish, failure.ErrorType);
        Assert.True(failure.NonRetryable);
        JsonArray messages = JsonNode.Parse(HarnessFixture.MessagesJson(_f.World.Llm.Calls[1].Request))!.AsArray();
        Assert.Equal("user", messages[^2]!["role"]!.GetValue<string>());
        Assert.Equal("system", messages[^1]!["role"]!.GetValue<string>());
        Assert.Contains("submit_investigation", messages[^1]!["content"]!.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARateLimitCheckpointsAndTheNextAttemptResumesByteIdentical()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "read_file", Read(HarnessFixture.Service)))
            .EnqueueFailure(new LlmCallException(LlmFailureKind.RateLimited, ErrorTypes.RateLimited, TimeSpan.FromSeconds(45), 429, null, null));
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator))));
        Assert.Equal(ErrorTypes.RateLimited, failure.ErrorType);
        Assert.False(failure.NonRetryable);
        Assert.Equal(TimeSpan.FromSeconds(45), failure.NextRetryDelay);

        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t2", "submit_investigation", HarnessFixture.Investigation()));
        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator), attempt: 2));

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal(2, outcome.Counters.Turns);
        Assert.Equal(HarnessFixture.MessagesJson(_f.World.Llm.Calls[1].Request), HarnessFixture.MessagesJson(_f.World.Llm.Calls[2].Request));
        CheckpointPointer pointer = (await _f.World.Checkpoints.GetLatestAsync(HarnessFixture.RunId, TestContext.Current.CancellationToken))!;
        Assert.Equal((2, 2), (pointer.Attempt, pointer.Turn));
    }

    [Fact]
    public async Task ASpendLimitCheckpointsFirstAndIsNotRetried()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "read_file", Read(HarnessFixture.Service)))
            .EnqueueFailure(new LlmCallException(LlmFailureKind.SpendLimit, ErrorTypes.SpendLimit, null, 429, null, null));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator))));

        Assert.Equal(ErrorTypes.SpendLimit, failure.ErrorType);
        Assert.True(failure.NonRetryable);
        Assert.Equal(1, (await _f.World.Checkpoints.GetLatestAsync(HarnessFixture.RunId, TestContext.Current.CancellationToken))!.Turn);
        CaseBudget budget = await _f.World.Budget.GetCaseBudgetAsync(TestWorld.Tenant, TestWorld.CaseId, _f.World.Time.GetUtcNow(), TestContext.Current.CancellationToken);
        Assert.Equal(0m, budget.ReservedUsd);
    }

    [Fact]
    public async Task SandboxdRejectsAStaleAttempt()
    {
        _f.Sandbox.Bind("sbx-1", HarnessFixture.RunId, 2);
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "read_file", Read(HarnessFixture.Service)));

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator))));

        Assert.Equal(ErrorTypes.StaleAttempt, failure.ErrorType);
        Assert.True(failure.NonRetryable);
    }

    [Fact]
    public async Task HeartbeatsContinueDuringALongToolCall()
    {
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        _f.Sandbox.ExecuteDelay = async ct =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
        };
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "run_build", new { }))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_repro", HarnessFixture.Repro()));

        Task<HarnessOutcome> run = _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Reproducer)));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        int before = _f.Beats.Count;
        for (int i = 0; i < 3; i++)
        {
            _f.World.Time.Advance(AgentCatalog.HeartbeatEvery);
            await WaitUntilAsync(() => _f.Beats.Count >= before + i + 1);
        }
        release.SetResult();
        HarnessOutcome outcome = await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.True(_f.Beats.Count >= before + 3);
    }

    [Fact]
    public async Task RepeatingACommandWithoutChangesIsBlocked()
    {
        for (int i = 1; i <= 3; i++) _f.World.Llm.Enqueue(FakeMessages.ToolUse($"t{i}", "run_command", new { argv = new[] { "dotnet", "test" } }));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Implementer)));

        Assert.Equal(AgentRunStatus.Blocked, outcome.Status);
        Assert.Equal(3, _f.World.Llm.Calls.Count);
    }

    [Fact]
    public async Task AnEngagedK3StopsTheRunBeforeAnyCall()
    {
        await _f.World.KillSwitches.EngageAsync(new KillSwitchEngagement(PauseLevel.K3, KillSwitchScope.Global, "test", _f.World.Time.GetUtcNow()), TestContext.Current.CancellationToken);

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator))));

        Assert.Equal(ErrorTypes.KillSwitchEngaged, failure.ErrorType);
        Assert.Empty(_f.World.Llm.Calls);
    }

    [Fact]
    public async Task ARequestedScopeChangeEndsTheRunWithThePaths()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "request_scope_change", new { paths = new[] { "src/Timekeeping.Api/Other.cs" }, reason = "needs a helper" }));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Implementer)));

        Assert.Equal(AgentRunStatus.ScopeChangeRequested, outcome.Status);
        Assert.Equal(["src/Timekeeping.Api/Other.cs"], outcome.ScopePaths);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }
}
