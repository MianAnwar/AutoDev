using System.Text.Json;
using System.Text.Json.Nodes;

namespace AutoDev.Integration.Tests.Support;

/// <summary>
/// The canned Claude responses of a Local run: one <c>{step-or-agent}.json</c> per <c>LlmCallOptions.ScriptKey</c>, read by
/// the real <c>ScriptedLlmClient</c> through <c>AutoDev:Llm:LocalScriptPath</c>. Every step answer is valid against its
/// <c>config/autodev-config</c> schema. Each agent answers its first turn with the tool calls of the whole job followed by its
/// <c>submit_*</c> call, so the harness, the PEP and <c>sandboxd</c> run every call for real.
/// </summary>
internal static class ScriptedModel
{
    private const string SuspectId = "s1";

    /// <summary>Writes the responses for <paramref name="repo"/> into <paramref name="folder"/>.</summary>
    public static void Write(string folder, TimekeepingRepo repo)
    {
        Directory.CreateDirectory(folder);
        foreach ((string key, JsonObject message) in Responses(repo))
            File.WriteAllText(Path.Join(folder, key + ".json"), message.ToJsonString());
    }

    private static IEnumerable<(string Key, JsonObject Message)> Responses(TimekeepingRepo repo)
    {
        yield return ("content-safety-screen", Step(new
        {
            injection = false, socialEngineering = false, credentialRequest = false, phiCategories = Array.Empty<string>(), riskDelta = 0,
            quotes = Array.Empty<object>(),
        }));
        yield return ("intake-triage", Step(new
        {
            result = "brief",
            brief = new
            {
                caseId = "",
                kind = "bug",
                severity = "S3",
                confidence = 0.9,
                component = "timekeeping",
                repo = TimekeepingRepo.Repo.FullName(),
                lob = new[] { "ALPHA" },
                securitySensitive = false,
                summary = "Billable hours are floored to the quarter hour instead of rounded.",
                observed = "A 7.7 hour shift bills 7.5 hours.",
                expected = "A 7.7 hour shift bills 7.75 hours.",
                repro = new[] { "Submit a 7.7 hour shift", "Open the timesheet" },
                acceptanceCriteria = new[] { "Billable hours round to the nearest quarter hour" },
                environment = "production",
                regressionSince = (string?)null,
                productOwner = (string?)null,
                noteShape = (string?)null,
                untrustedInputNotes = Array.Empty<string>(),
                missingInfo = Array.Empty<string>(),
            },
            questions = (object?)null,
        }));
        yield return ("diagnosis-synthesizer", Step(new
        {
            rootCause = "ShiftService.BillableHours floors to the quarter hour where the policy rounds to the nearest quarter hour.",
            evidence = new[] { SuspectId },
            confidence = 0.9,
            alternatives = Array.Empty<object>(),
            blastRadius = "Billable hours on every timesheet.",
        }));
        yield return ("solution-planner", Step(new
        {
            planVersion = 1,
            recommended = "A",
            options = new[]
            {
                new
                {
                    id = "A",
                    title = "Round billable hours to the nearest quarter hour",
                    scopePaths = new[] { TimekeepingRepo.Service },
                    newFiles = Array.Empty<string>(),
                    steps = new[] { "Replace Math.Floor with Math.Round away from zero in ShiftService.BillableHours" },
                    tests = new[] { TimekeepingRepo.ReproTestName },
                    expectedTestChanges = Array.Empty<object>(),
                    contractChanges = Array.Empty<string>(),
                    estimatedLines = 2,
                    newDependencies = Array.Empty<string>(),
                    rollback = "Revert the commit.",
                    risks = Array.Empty<string>(),
                },
            },
        }));
        yield return ("plan-critic", Step(new
        {
            blocking = Array.Empty<object>(), advisory = Array.Empty<string>(), scopeCheck = "The plan stays in ShiftService.", feedbackAddressed = Array.Empty<object>(),
        }));
        yield return ("change-reviewer", Step(new { blocking = Array.Empty<object>(), nits = Array.Empty<object>(), planConformance = "Matches option A." }));
        yield return ("retrospective-analyst", Step(new
        {
            outcome = "Closed after review of plan v1.",
            signals = new[] { "plan_rejected" },
            evalCandidates = Array.Empty<object>(),
            proposedChanges = Array.Empty<string>(),
        }));
        yield return ("pr-narrator", Step(new
        {
            title = "Round billable hours to the nearest quarter hour",
            body = "ShiftService.BillableHours floored hours to the quarter hour. It now rounds to the nearest quarter hour, and a regression test covers 7.7 hours.",
        }));

        yield return ("investigator", Agent(
            Tool("record_evidence", new { id = SuspectId, path = TimekeepingRepo.Service, lines = "9-9", claim = "BillableHours floors instead of rounding." }),
            Tool("submit_investigation", new
            {
                status = "localized",
                suspects = new[] { new { id = SuspectId, path = TimekeepingRepo.Service, lines = "9-9", sha = repo.Sha, claim = "BillableHours floors instead of rounding." } },
                introducedBy = new { pr = (string?)null, release = (string?)null, commit = (string?)null },
                openQuestions = Array.Empty<string>(),
                notes = "Math.Floor on line 9.",
                handoffNotes = "",
            })));
        yield return ("reproducer", Agent(
            Tool("write_test_file", new { path = TimekeepingRepo.ReproTestPath, content = TimekeepingRepo.ReproTest }),
            Tool("submit_repro", new
            {
                status = "reproduced",
                testPath = TimekeepingRepo.ReproTestPath,
                testNames = new[] { TimekeepingRepo.ReproTestName },
                filter = $"FullyQualifiedName~{TimekeepingRepo.ReproTestName}",
                notes = "7.7 hours bills 7.5.",
                handoffNotes = "",
            })));
        yield return ("implementer", Agent(
            Tool("str_replace_based_edit_tool", new
            {
                command = "str_replace", path = TimekeepingRepo.Service, old_str = TimekeepingRepo.BuggyLine, new_str = TimekeepingRepo.FixedLine,
            }),
            Tool("submit_change", new
            {
                status = "done",
                summary = "BillableHours rounds to the nearest quarter hour.",
                tests = new { filter = $"FullyQualifiedName~{TimekeepingRepo.ReproTestName}", passed = true, notes = "" },
                handoffNotes = "",
            })));
    }

    // A structured-output step answer: one text block holding the JSON.
    private static JsonObject Step(object output) => Message("end_turn", [new JsonObject { ["type"] = "text", ["text"] = JsonSerializer.Serialize(output) }]);

    // An agent turn: a signed (empty) thinking block, as Opus 5.5 returns it, then the tool calls in order.
    private static JsonObject Agent(params JsonObject[] tools) =>
        Message("tool_use", [new JsonObject { ["type"] = "thinking", ["thinking"] = "", ["signature"] = "sig_scripted" }, .. tools]);

    private static JsonObject Tool(string name, object input) => new()
    {
        ["type"] = "tool_use",
        ["id"] = $"toolu_{name}",
        ["name"] = name,
        ["input"] = JsonSerializer.SerializeToNode(input),
    };

    private static JsonObject Message(string stopReason, JsonObject[] content) => new()
    {
        ["id"] = "msg_scripted",
        ["type"] = "message",
        ["role"] = "assistant",
        ["model"] = "claude-opus-5-5",
        ["content"] = new JsonArray([.. content]),
        ["stop_reason"] = stopReason,
        ["stop_sequence"] = null,
        ["usage"] = new JsonObject
        {
            ["input_tokens"] = 1_000, ["output_tokens"] = 200, ["cache_read_input_tokens"] = 0, ["cache_creation_input_tokens"] = 0,
            ["cache_creation"] = new JsonObject { ["ephemeral_5m_input_tokens"] = 0, ["ephemeral_1h_input_tokens"] = 0 },
        },
    };
}
