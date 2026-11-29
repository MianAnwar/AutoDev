using System.Text;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Agents.Harness;
using AutoDev.Agents.Pep;
using AutoDev.Agents.Sandbox;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Data.KillSwitches;
using AutoDev.Sandbox.Protocol;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Tests.Harness;

/// <summary>
/// Caps per tool call, not only per turn (spec Sections 5.3 and 5.4, finding HYG-8), the wall clock persisted before a
/// long execute, and the harness side of the PHI-fixture deny-list (finding HYG-1).
/// </summary>
public sealed class PerCallCapsTests
{
    private readonly HarnessFixture _f = new();
    private int _builds;

    public PerCallCapsTests() => _f.Sandbox.BuildResult = () =>
    {
        _builds++;
        return new ExecReply { ExitCode = 0, Stdout = "Build succeeded." };
    };

    private static object Read(string path) => new { path, startLine = 1, endLine = 40 };

    private async Task<string> TranscriptAsync(HarnessOutcome outcome)
    {
        var text = new StringBuilder();
        foreach (var segment in outcome.Transcript)
            text.Append(Encoding.UTF8.GetString(await _f.World.Artifacts.GetContentAsync(segment, TestContext.Current.CancellationToken)));
        return text.ToString();
    }

    [Fact]
    public async Task ParallelToolUseIsDisabledOnEveryTurn()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "submit_investigation", HarnessFixture.Investigation()));

        await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator)));

        string toolChoice = _f.World.Llm.Calls[0].Request.RawBodyData["tool_choice"].GetRawText();
        Assert.Contains("\"type\":\"auto\"", toolChoice, StringComparison.Ordinal);
        Assert.Contains("\"disable_parallel_tool_use\":true", toolChoice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ParallelCallsBeyondTheToolCallCapAreNotRun()
    {
        AgentBudget budget = AgentCatalog.Get(AgentKind.Investigator).Budget with { ToolCalls = 2 };
        var blocks = Enumerable.Range(1, 4).Select(i => FakeMessages.ToolUseBlock($"t{i}", "read_file", Read(HarnessFixture.Service))).Prepend(FakeMessages.Thinking("sig"));
        _f.World.Llm.Enqueue(FakeMessages.Create("tool_use", blocks));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator, budget)));

        Assert.Equal(AgentBudgetStop.ToolCalls, outcome.BudgetStop);
        Assert.Equal(2, outcome.Counters.ToolCalls);
        Assert.Equal(0, outcome.Counters.PolicyDenials);
        string transcript = await TranscriptAsync(outcome);
        Assert.Equal(2, transcript.Split($"Not run ({DenyReasons.Budget})").Length - 1);
    }

    [Fact]
    public async Task AnExecuteThatCouldOutrunTheWallClockIsNotRun()
    {
        _f.World.Llm.Enqueue((_, _) =>
        {
            _f.World.Time.Advance(TimeSpan.FromMinutes(40));
            return Task.FromResult(FakeMessages.ToolUse("t1", "run_build", new { }));
        });

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Implementer)));

        Assert.Equal(0, _builds);
        Assert.Equal(AgentBudgetStop.WallClock, outcome.BudgetStop);
        Assert.Contains($"Not run ({DenyReasons.Budget})", await TranscriptAsync(outcome), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AKillSwitchEngagedDuringATurnStopsItsToolCalls()
    {
        _f.World.Llm.Enqueue(async (_, ct) =>
        {
            await _f.World.KillSwitches.EngageAsync(new KillSwitchEngagement(PauseLevel.K3, KillSwitchScope.Global, "test", _f.World.Time.GetUtcNow()), ct);
            return FakeMessages.ToolUse("t1", "run_build", new { });
        });

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Implementer))));

        Assert.Equal(ErrorTypes.KillSwitchEngaged, failure.ErrorType);
        Assert.Equal(0, _builds);
    }

    [Fact]
    public async Task ElapsedTimeIsPersistedBeforeAnExecuteSoARetryKeepsTheWallClock()
    {
        _f.Sandbox.ExecuteDelay = _ => throw new IOException("pod lost during the build");
        _f.World.Llm.Enqueue((_, _) =>
        {
            _f.World.Time.Advance(TimeSpan.FromMinutes(30));
            return Task.FromResult(FakeMessages.ToolUse("t1", "run_build", new { }));
        });
        AgentRunInput input = HarnessFixture.Input(AgentKind.Implementer);
        await Assert.ThrowsAsync<IOException>(() => _f.RunAsync(HarnessFixture.Request(input)));

        InMemorySandbox fresh = HarnessFixture.BaseSandbox();
        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(input, attempt: 2), fresh);

        Assert.Equal(AgentBudgetStop.WallClock, outcome.BudgetStop);
        Assert.True(outcome.Counters.Elapsed >= TimeSpan.FromMinutes(30));
        Assert.Single(_f.World.Llm.Calls);
    }

    [Fact]
    public async Task SearchHitsInPhiFixturesNeverReachTheModel()
    {
        _f.Sandbox.WithFile("tests/fixtures/phi/patients.json", "{\"mrn\":\"MRN 0042\"}").WithFile("src/Timekeeping.Api/Notes.cs", "// MRN format check");
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "search_code", new { query = "MRN", pathGlob = "" }))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_investigation", HarnessFixture.Investigation()));

        await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator)));

        string second = HarnessFixture.MessagesJson(_f.World.Llm.Calls[1].Request);
        Assert.Contains("Notes.cs", second, StringComparison.Ordinal);
        Assert.DoesNotContain("MRN 0042", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABareRgRunsWithThePhiFixtureExclusions()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "run_command", new { argv = new[] { "rg", "Round" } }))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_change", HarnessFixture.Change()));

        await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Implementer)));

        Assert.Contains("--iglob=!**/fixtures/phi/**", HarnessFixture.MessagesJson(_f.World.Llm.Calls[1].Request), StringComparison.Ordinal);
    }
}
