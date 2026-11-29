using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Agents.Harness;
using AutoDev.Agents.Tests.Support;
using AutoDev.Contracts.Model;

namespace AutoDev.Agents.Tests.Harness;

/// <summary>
/// Quote hashes on cited evidence (spec Sections 2.3 row 15 and 5.3): the harness hashes the lines it reads back from
/// <c>sandboxd</c> by the rule the sandbox controller's <c>ValidateEvidence</c> checks (lines joined with <c>\n</c>, no
/// trailing <c>\r</c>), and refuses a range that does not exist.
/// </summary>
public sealed class EvidenceQuoteTests
{
    private readonly HarnessFixture _f = new();

    /// <summary>The validator's rule, written out independently of <see cref="EvidenceQuotes"/>.</summary>
    public static string Hash(params string[] lines) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));

    [Fact]
    public async Task RecordedEvidenceCarriesTheHashOfTheCitedLinesAndAMissingRangeIsSentBack()
    {
        _f.World.Llm.Enqueue(FakeMessages.ToolUse("t1", "record_evidence", new { id = "E1", path = HarnessFixture.Service, lines = "2-3", claim = "Floor truncates" }))
            .Enqueue(FakeMessages.ToolUse("t2", "record_evidence", new { id = "E2", path = HarnessFixture.Service, lines = "3-90", claim = "Past the end" }))
            .Enqueue(FakeMessages.ToolUse("t3", "record_evidence", new { id = "E3", path = "src/Missing.cs", lines = "1", claim = "No such file" }))
            .Enqueue(FakeMessages.ToolUse("t4", "submit_investigation", HarnessFixture.Investigation()));

        HarnessOutcome outcome = await _f.RunAsync(HarnessFixture.Request(HarnessFixture.Input(AgentKind.Investigator)));

        EvidenceRecord evidence = Assert.Single(outcome.Evidence);
        Assert.Equal(Hash("{", "    return Math.Floor(x);"), evidence.QuoteSha256);
        Assert.Contains("Not recorded: src/Timekeeping.Api/Shifts/ShiftService.cs has 4 lines", HarnessFixture.MessagesJson(_f.World.Llm.Calls[2].Request), StringComparison.Ordinal);
        Assert.Contains("Not recorded: lines 1-1 of src/Missing.cs cannot be read (NotFound)", HarnessFixture.MessagesJson(_f.World.Llm.Calls[3].Request), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("12-30", 12, 30)]
    [InlineData("41", 41, 41)]
    [InlineData("L7-L9", 7, 9)]
    [InlineData(" 3 - 5 ", 3, 5)]
    public void LineRangesParse(string lines, int start, int end)
    {
        Assert.True(EvidenceQuotes.TryParseLines(lines, out int s, out int e));
        Assert.Equal((start, end), (s, e));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0-3")]
    [InlineData("9-3")]
    [InlineData("-3")]
    [InlineData("1-2-3")]
    [InlineData("a-b")]
    public void InvalidLineRangesAreRejected(string lines) => Assert.False(EvidenceQuotes.TryParseLines(lines, out _, out _));

    [Fact]
    public void CarriageReturnsAreNotPartOfTheQuote() =>
        Assert.Equal(Hash("a", "b"), EvidenceQuotes.Sha256("a\r\nb\r"));

    [Fact]
    public void OnlySuspectsCitingAHashedRangeGetAQuoteHash()
    {
        var report = (JsonObject)JsonNode.Parse("""
            {"suspects":[
              {"id":"E1","path":"src/A.cs","lines":"3-4","sha":"3f9a1c2","claim":"x"},
              {"id":"E2","path":"src/A.cs","lines":"3-5","sha":"3f9a1c2","claim":"y"},
              {"id":"E3","path":"src/B.cs","lines":"3-4","sha":"3f9a1c2","claim":"z"}]}
            """)!;

        EvidenceQuotes.AttachTo(report, [new EvidenceRecord("E1", "src/A.cs", "L3-L4", "x", "abc123")]);

        JsonArray suspects = report["suspects"]!.AsArray();
        Assert.Equal("abc123", suspects[0]!["quoteSha256"]!.GetValue<string>());
        Assert.Null(suspects[1]!["quoteSha256"]);
        Assert.Null(suspects[2]!["quoteSha256"]);
    }
}
