using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Agents.Harness;
using AutoDev.Agents.Sandbox;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Tests.Harness;

/// <summary>
/// Resume across activity attempts (spec Section 5.4 Resume): the checkpoint references an <c>agent.workspace_patch</c>
/// and the lease, a retried attempt re-acquires a sandbox rebuilt from the base SHA plus that patch, and an older
/// attempt is refused once a newer one owns the run.
/// </summary>
public sealed class ResumeTests
{
    private readonly HarnessFixture _f = new();

    private static LlmCallException RateLimited() => new(LlmFailureKind.RateLimited, ErrorTypes.RateLimited, TimeSpan.FromSeconds(45), 429, null, null);

    private async Task<CheckpointDocument> LatestCheckpointAsync() =>
        (await new CheckpointManager(_f.World.Artifacts, _f.World.Checkpoints, _f.World.Time)
            .LoadAsync(HarnessFixture.RunId, TestContext.Current.CancellationToken))!.Value.Document;

    [Fact]
    public async Task TheCheckpointReferencesTheWorkspacePatchArtifactAndTheLease()
    {
        AgentRunInput input = HarnessFixture.Input(AgentKind.Implementer);
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "str_replace_based_edit_tool",
                new { command = "str_replace", path = HarnessFixture.Service, old_str = "Math.Floor(x)", new_str = "Math.Round(x)" }))
            .EnqueueFailure(RateLimited());

        await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(input)));

        CheckpointDocument checkpoint = await LatestCheckpointAsync();
        Assert.Equal(ArtifactTypes.AgentWorkspacePatch, checkpoint.PatchRef!.Type);
        Assert.Equal(input.Sandbox, checkpoint.Sandbox);
        string patch = System.Text.Encoding.UTF8.GetString(await _f.World.Artifacts.GetContentAsync(checkpoint.PatchRef, TestContext.Current.CancellationToken));
        Assert.Contains("+    return Math.Round(x);", patch, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARetriedAttemptRebuildsAFreshSandboxFromTheCheckpointPatch()
    {
        AgentRunInput input = HarnessFixture.Input(AgentKind.Implementer);
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "str_replace_based_edit_tool",
                new { command = "str_replace", path = HarnessFixture.Service, old_str = "Math.Floor(x)", new_str = "Math.Round(x)" }))
            .EnqueueFailure(RateLimited());
        await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(input)));

        InMemorySandbox fresh = HarnessFixture.BaseSandbox();
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t2", "submit_change", HarnessFixture.Change()));
        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(input, attempt: 2), fresh);

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Equal(input.Sandbox with { Attempt = 2 }, outcome.Sandbox);
        Assert.Equal(2, fresh.BoundAttempt);
        Assert.Contains("Math.Round(x)", fresh.FileContent(HarnessFixture.Service), StringComparison.Ordinal);
        Assert.Equal(2, (await LatestCheckpointAsync()).Sandbox!.Attempt);
    }

    [Fact]
    public async Task AnOlderAttemptIsRefusedOnceANewerOneReacquired()
    {
        AgentRunInput input = HarnessFixture.Input(AgentKind.Investigator);
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "read_file", new { path = HarnessFixture.Service, startLine = 1, endLine = 40 }))
            .EnqueueFailure(RateLimited());
        await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(input)));
        _f.World.Llm.EnqueueFailure(RateLimited());
        await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(input, attempt: 3)));
        int calls = _f.World.Llm.Calls.Count;

        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => _f.RunAsync(HarnessFixture.Request(input, attempt: 2)));

        Assert.Equal(ErrorTypes.StaleAttempt, failure.ErrorType);
        Assert.True(failure.NonRetryable);
        Assert.Equal(calls, _f.World.Llm.Calls.Count);
        Assert.Equal(3, (await LatestCheckpointAsync()).Sandbox!.Attempt);
    }

    [Fact]
    public async Task AnInvalidReproTestNameIsSentBackAndOnlyIdentifiersAreReturned()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "submit_repro", HarnessFixture.Repro("RoundsToQuarterHour; rm -rf /")))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_repro", HarnessFixture.Repro()));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Reproducer)));

        Assert.Equal(AgentRunStatus.Completed, outcome.Status);
        Assert.Contains("$.testNames", HarnessFixture.MessagesJson(_f.World.Llm.Calls[1].Request), StringComparison.Ordinal);
        Assert.Equal([HarnessFixture.ReproTest], ReproTestNames.From(outcome.Submitted));
    }

    [Theory]
    [InlineData("Timekeeping.Api.Tests.ShiftTests.RoundsToQuarterHour", true)]
    [InlineData("ShiftTests.RoundsToQuarterHour", true)]
    [InlineData("RoundsToQuarterHour", false)]
    [InlineData("ShiftTests.Rounds(x: 1)", false)]
    [InlineData("ShiftTests.Rounds|FullyQualifiedName~Other", false)]
    [InlineData("Shift Tests.Rounds", false)]
    public void ReproTestNamesAreFullyQualifiedIdentifiers(string name, bool valid) => Assert.Equal(valid, ReproTestNames.IsValid(name));
}
