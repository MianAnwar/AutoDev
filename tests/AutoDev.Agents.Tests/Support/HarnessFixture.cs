using System.Collections.Concurrent;
using Anthropic.Models.Messages;
using AutoDev.Activities.LlmSteps.Config;
using AutoDev.Agents.Harness;
using AutoDev.Agents.Pep;
using AutoDev.Agents.Sandbox;
using AutoDev.Agents.Tools;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Policy.Evaluation;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoDev.Agents.Tests.Support;

/// <summary>A harness wired to the scripted model, the in-memory sandbox and in-memory stores.</summary>
internal sealed class HarnessFixture
{
    public const string RunId = "ar_01JTESTRUN0000000000000000";
    public const string Service = "src/Timekeeping.Api/Shifts/ShiftService.cs";
    public const string TestFile = "tests/Timekeeping.Api.Tests/ShiftTests.cs";

    public TestWorld World { get; } = new();

    public InMemorySandbox Sandbox { get; } = BaseSandbox();

    /// <summary>A pod at the base SHA, unbound.</summary>
    public static InMemorySandbox BaseSandbox() => new InMemorySandbox(TestWorld.RunTokenKey)
        .WithFile(Service, "public decimal Round(decimal x)\n{\n    return Math.Floor(x);\n}")
        .WithFile(TestFile, "[Fact]\npublic void RoundsToQuarterHour()\n{\n        Assert.Equal(15, rounded);\n}");

    public ConcurrentQueue<object?> Beats { get; } = new();

    public AgentHarness Harness() => Harness(Sandbox);

    /// <summary>A harness whose in-process binder rebuilds <paramref name="sandbox"/> (a fresh pod for a retried attempt).</summary>
    public AgentHarness Harness(InMemorySandbox sandbox) => Harness(new InMemorySandboxBinder(sandbox, World.Artifacts));

    /// <summary>A harness that binds attempts through <paramref name="binder"/>, for example the Production binder.</summary>
    public AgentHarness Harness(ISandboxBinder binder) =>
        new(World.Llm, World.Budget, World.Artifacts, World.Checkpoints, new KillSwitchGate(World.KillSwitches),
            binder, World.Time, NullLogger<AgentHarness>.Instance);

    public static AgentRunInput Input(AgentKind kind, AgentBudget? budget = null) => new()
    {
        AgentRunId = RunId,
        Agent = kind,
        Scope = TestWorld.Scope(kind == AgentKind.Implementer ? PhaseKind.Implement : PhaseKind.Investigate),
        Effort = AutoDev.Contracts.Model.Effort.Medium,
        Inputs = [],
        ConfigSnapshot = new ArtifactRef("art_config", "00", "case.manifest"),
        Pin = TestWorld.Pin,
        Sandbox = new SandboxLease("sbx-1", "http://sandbox.test", AgentCatalog.Get(kind).Sandbox, RunId, 1, new DateTimeOffset(2026, 11, 24, 17, 0, 0, TimeSpan.Zero), "sha256:img"),
        Budget = budget ?? AgentCatalog.Get(kind).Budget,
        ApprovedScope = kind == AgentKind.Implementer ? [Service] : [],
        ApprovedTier = kind == AgentKind.Implementer ? RiskTier.Medium : null,
    };

    public static HarnessRequest Request(AgentRunInput input, int attempt = 1, IReadOnlyList<ExpectedTestChange>? expected = null)
    {
        AgentDefinition agent = AgentCatalog.Get(input.Agent);
        AgentBundle bundle = TestWorld.Config.Agent(agent.Name);
        var evaluator = new PolicyEvaluator(TestWorld.Policy);
        bool implementer = input.Agent == AgentKind.Implementer;
        var pep = new PepContext(agent.Name, evaluator.AllowedTools(agent.Name), evaluator.Paths(input.Pin.Repo.FullName()), evaluator.WritableGlobs(agent.Name),
            implementer ? [.. input.ApprovedScope, .. input.NewFiles] : [], implementer, input.PlannedDependencies, expected ?? [], false);
        return new HarnessRequest(input, attempt, bundle, bundle.SystemText, ToolCatalog.For(pep.AllowedTools, agent.SubmitTool, bundle.SubmitSchema),
            [new TextBlockParam { Text = "Synthetic task: localize the rounding defect." }], 200, input.Budget, pep, AgentCatalog.HeartbeatEvery);
    }

    public Task<HarnessOutcome> RunAsync(HarnessRequest request) => RunAsync(request, Sandbox);

    public Task<HarnessOutcome> RunAsync(HarnessRequest request, InMemorySandbox sandbox) =>
        Harness(sandbox).RunAsync(request, sandbox, new SandboxCallContexts(TestWorld.RunTokenKey), Beats.Enqueue, TestContext.Current.CancellationToken);

    public static string MessagesJson(MessageCreateParams request) => request.RawBodyData["messages"].GetRawText();

    public static object Investigation(string status = "localized") => new
    {
        status,
        suspects = new[] { new { id = "E1", path = Service, lines = "3-3", sha = "3f9a1c27d4e5", claim = "Floor truncates instead of rounding" } },
        introducedBy = new { pr = (string?)null, release = (string?)null, commit = (string?)null },
        openQuestions = Array.Empty<string>(),
        notes = "",
        handoffNotes = "Check the rounding helper.",
    };

    public const string ReproTest = "Timekeeping.Api.Tests.ShiftTests.RoundsToQuarterHour";

    public static object Repro(params string[] testNames) => new
    {
        status = "reproduced",
        testPath = TestFile,
        testNames = testNames.Length > 0 ? testNames : [ReproTest],
        filter = "ShiftTests",
        notes = "",
        handoffNotes = "",
    };

    public static object Change(string status = "done") => new
    {
        status,
        summary = "Round instead of floor",
        tests = new { filter = "ShiftTests", passed = true, notes = "" },
        handoffNotes = "",
    };
}
