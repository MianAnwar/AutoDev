using System.Collections.Concurrent;
using System.Text;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Agents.Activities;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Model;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Temporalio.Exceptions;
using Temporalio.Testing;

namespace AutoDev.Agents.Tests.Harness;

/// <summary>The agent activity classes end to end: runner, harness, outputs and heartbeats (spec Section 5.3).</summary>
public sealed class AgentActivitiesTests
{
    private readonly HarnessFixture _f = new();

    private AgentRunner Runner() => new(_f.Harness(), _f.World.ConfigSource, _f.World.PolicySource, _f.World.Artifacts, _f.Sandbox,
        Options.Create(new AgentOptions { RunTokenKeyBase64 = Convert.ToBase64String(TestWorld.RunTokenKey) }), _f.World.Time, NullLogger<AgentRunner>.Instance);

    [Fact]
    public async Task TheInvestigatorActivityWritesTheReportAndHeartbeats()
    {
        ArtifactRef brief = await _f.World.PutAsync(ArtifactTypes.IntakeCaseBrief, """{"summary":"Shift rounding is off by a quarter hour"}""");
        AgentRunInput input = HarnessFixture.Input(AgentKind.Investigator) with { Inputs = [brief] };
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "record_evidence", new { id = "E1", path = HarnessFixture.Service, lines = "3-3", claim = "Floor truncates" }))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_investigation", HarnessFixture.Investigation()));
        var beats = new ConcurrentQueue<object?[]>();
        var env = new ActivityEnvironment { Heartbeater = beats.Enqueue };

        AgentRunResult result = await env.RunAsync(() => new ExploreAgentActivities(Runner()).RunInvestigatorAgentAsync(input));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(ArtifactTypes.InvestigationReport, result.OutputRef!.Type);
        Assert.Equal(ArtifactTypes.AgentHandoff, result.HandoffNotesRef!.Type);
        string handoff = Encoding.UTF8.GetString(await _f.World.Artifacts.GetContentAsync(result.HandoffNotesRef, TestContext.Current.CancellationToken));
        Assert.Contains("\"handoffNotes\":\"Check the rounding helper.\"", handoff, StringComparison.Ordinal);
        Assert.Equal(ArtifactTypes.AgentTranscript, result.TranscriptRef!.Type);
        Assert.Equal(result.TranscriptRef, result.TranscriptSegments[^1]);
        Assert.Equal(input.Sandbox, result.Sandbox);
        string report = Encoding.UTF8.GetString(await _f.World.Artifacts.GetContentAsync(result.OutputRef, TestContext.Current.CancellationToken));
        Assert.Contains("\"evidence\":[{\"id\":\"E1\"", report, StringComparison.Ordinal);
        // The cross-check with ValidateEvidence: suspects carry lines, sha and quoteSha256 (spec Section 5.3).
        System.Text.Json.Nodes.JsonNode suspect = System.Text.Json.Nodes.JsonNode.Parse(report)!["suspects"]![0]!;
        Assert.Equal("3-3", suspect["lines"]!.GetValue<string>());
        Assert.Equal(TestWorld.Pin.BaseSha, suspect["sha"]!.GetValue<string>());
        Assert.Equal(EvidenceQuoteTests.Hash("    return Math.Floor(x);"), suspect["quoteSha256"]!.GetValue<string>());
        Assert.NotEmpty(beats);
        Assert.Contains("artifact:intake.case_brief", HarnessFixture.MessagesJson(_f.World.Llm.Calls[0].Request), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheImplementerWritesImplResultAndNeverAChangesetFromModelText()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "str_replace_based_edit_tool",
                new { command = "str_replace", path = HarnessFixture.Service, old_str = "Math.Floor(x)", new_str = "Math.Round(x)" }))
            .Enqueue(FakeMessages.ToolUse("t2", "submit_change", HarnessFixture.Change()));

        AgentRunResult result = await new ActivityEnvironment().RunAsync(() =>
            new ImplementAgentActivities(Runner()).RunImplementerAgentAsync(HarnessFixture.Input(AgentKind.Implementer)));

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Null(result.OutputRef);
        Assert.Equal(ArtifactTypes.ImplResult, result.ResultRef!.Type);
        string body = Encoding.UTF8.GetString(await _f.World.Artifacts.GetContentAsync(result.ResultRef, TestContext.Current.CancellationToken));
        Assert.Contains("\"status\":\"done\"", body, StringComparison.Ordinal);
        Assert.Contains("\"filesChanged\":1", body, StringComparison.Ordinal);
        PayloadGuardCheck(result);
    }

    [Fact]
    public async Task TheWrongAgentForTheActivityIsRejected()
    {
        var failure = await Assert.ThrowsAsync<ApplicationFailureException>(() => new ActivityEnvironment().RunAsync(() =>
            new ExploreAgentActivities(Runner()).RunReproducerAgentAsync(HarnessFixture.Input(AgentKind.Investigator))));
        Assert.True(failure.NonRetryable);
    }

    private static void PayloadGuardCheck(AgentRunResult result) => AutoDev.Contracts.Temporal.PayloadGuard.EnsureWithinLimit(result);
}
