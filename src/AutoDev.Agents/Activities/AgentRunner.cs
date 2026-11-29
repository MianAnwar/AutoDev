using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic.Models.Messages;
using AutoDev.Activities.LlmSteps.Config;
using AutoDev.Activities.LlmSteps.Prompting;
using AutoDev.Agents.Harness;
using AutoDev.Agents.Pep;
using AutoDev.Agents.Sandbox;
using AutoDev.Agents.Telemetry;
using AutoDev.Agents.Tools;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Observability;
using AutoDev.Policy;
using AutoDev.Policy.Changesets;
using AutoDev.Policy.Evaluation;
using AutoDev.Sandbox.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Temporalio.Activities;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Activities;

/// <summary>
/// Runs one agent activity (spec Sections 5.3 to 5.5): resolves the agent bundle, tightens the budget with policy,
/// builds the PEP context and the first turn (spotlighted inputs, feedback, screened hand-off notes, the task), runs
/// the harness inside an <c>invoke_agent</c> span, and writes the agent's artifact. The Implementer writes
/// <c>impl.result</c>; its <c>impl.changeset</c> comes from the <c>ExtractChangeset</c> activity, never from model text.
/// Hand-off notes go to an <c>agent.handoff</c> artifact. The result names the lease the run ended on, which differs
/// from the input's when a retried attempt re-acquired its sandbox.
/// </summary>
public sealed class AgentRunner(
    AgentHarness harness,
    IConfigBundleSource config,
    IPolicySource policy,
    IArtifactStore artifacts,
    ISandboxGatewayFactory sandboxes,
    IOptions<AgentOptions> options,
    TimeProvider time,
    ILogger<AgentRunner> logger)
{
    /// <summary>Runs <paramref name="kind"/> for <paramref name="input"/> inside the current activity.</summary>
    public async Task<AgentRunResult> RunAsync(AgentKind kind, AgentRunInput input)
    {
        if (input.Agent != kind)
            throw new ApplicationFailureException("Agent kind does not match the activity", errorType: ErrorTypes.BadRequest, nonRetryable: true);
        ActivityExecutionContext context = ActivityExecutionContext.Current;
        CancellationToken ct = context.CancellationToken;
        int attempt = context.Info.Attempt;

        AgentDefinition agent = AgentCatalog.Get(kind);
        AgentBundle bundle = config.Current.Agent(agent.Name);
        var evaluator = new PolicyEvaluator(policy.Current);
        string repo = input.Pin.Repo.FullName();
        AgentBudget budget = evaluator.AgentBudget(agent.Name, Tighter(input.Budget, agent.Budget));

        using Activity? span = AutoDevTelemetry.Source.StartActivity(SpanNames.InvokeAgent(agent.Name));
        span?.SetTag(TelemetryAttributes.GenAiOperationName, "invoke_agent");
        span?.SetTag(TelemetryAttributes.GenAiAgentName, agent.Name);
        span?.SetTag(TelemetryAttributes.AgentVersion, bundle.Version);
        span?.SetTag(TelemetryAttributes.GenAiConversationId, Identifiers.ConversationId(input.Scope.CaseId,
            kind == AgentKind.Implementer ? PhaseKind.Implement : PhaseKind.Investigate, input.Scope.AttemptLabel, agent.Name));
        span?.SetTag(TelemetryAttributes.Effort, input.Effort.ToString().ToLowerInvariant());
        span?.SetTag(TelemetryAttributes.CaseId, input.Scope.CaseId);
        AgentLog.Started(logger, agent.Name, input.AgentRunId, attempt, input.Scope.CaseId, input.Effort.ToString());

        PepContext pep = await PepContextAsync(input, agent, evaluator, repo, ct);
        (List<ContentBlockParam> content, long chars) = await FirstTurnAsync(input, agent, budget, attempt, ct);
        string? guide = config.Current.RepoGuide(repo);
        string system = guide is null ? bundle.SystemText : $"{bundle.SystemText}\n\n## Repo guide (trusted configuration)\n\n{guide}";
        var request = new HarnessRequest(input, attempt, bundle, system, ToolCatalog.For(pep.AllowedTools, agent.SubmitTool, bundle.SubmitSchema),
            content, chars, budget, pep, AgentCatalog.HeartbeatEvery);

        var contexts = new SandboxCallContexts(options.Value.RunTokenKey());
        HarnessOutcome outcome = await harness.RunAsync(request, sandboxes, contexts, details => context.Heartbeat(details), ct);

        ManifestProducer producer = Producer(input, bundle);
        (ArtifactRef? output, ArtifactRef? result) = await WriteOutputsAsync(kind, input, producer, outcome,
            sandboxes.For(outcome.Sandbox), contexts.For(outcome.Sandbox, input.AgentRunId, attempt), ct);
        ArtifactRef? handoff = await WriteHandoffAsync(input, producer, outcome, ct);

        AutoDevTelemetry.AgentTurns.Record(outcome.Counters.Turns, new(MetricLabels.Agent, agent.Name), new(MetricLabels.Version, bundle.Version));
        span?.SetTag(TelemetryAttributes.Turns, outcome.Counters.Turns);
        span?.SetTag(TelemetryAttributes.ToolCalls, outcome.Counters.ToolCalls);
        span?.SetTag(TelemetryAttributes.BudgetRemainingUsd, (double)(budget.Usd - outcome.Counters.CostUsd));
        AgentLog.Completed(logger, agent.Name, input.AgentRunId, outcome.Status.ToString(), outcome.Counters.Turns, outcome.Counters.ToolCalls, outcome.Counters.CostUsd);

        return new AgentRunResult
        {
            Status = outcome.Status,
            OutputRef = output,
            ResultRef = result,
            TranscriptRef = outcome.Transcript.Count > 0 ? outcome.Transcript[^1] : null,
            TranscriptSegments = outcome.Transcript,
            Sandbox = outcome.Sandbox,
            CheckpointRef = outcome.Checkpoint,
            HandoffNotesRef = handoff,
            BudgetStop = outcome.BudgetStop,
            Turns = outcome.Counters.Turns,
            ToolCalls = outcome.Counters.ToolCalls,
            PolicyDenials = outcome.Counters.PolicyDenials,
            CostUsd = outcome.Counters.CostUsd,
            RequestedScopePaths = outcome.ScopePaths,
            ReproTestNames = kind == AgentKind.Reproducer ? ReproTestNames.From(outcome.Submitted) : [],
            RefusalCategory = outcome.RefusalCategory,
        };
    }

    private async Task<PepContext> PepContextAsync(AgentRunInput input, AgentDefinition agent, PolicyEvaluator evaluator, string repo, CancellationToken ct)
    {
        bool implementer = agent.Kind == AgentKind.Implementer;
        return new PepContext(
            agent.Name,
            evaluator.AllowedTools(agent.Name),
            evaluator.Paths(repo),
            evaluator.WritableGlobs(agent.Name),
            implementer ? [.. input.ApprovedScope, .. input.NewFiles] : [],
            TestsWritable: implementer,
            input.PlannedDependencies,
            implementer ? await ExpectedTestChangesAsync(input.Inputs, ct) : [],
            MirrorEgressAllowed: implementer && input.PlannedDependencies.Count > 0);
    }

    // The approved option is the gate decision's optionId in plan.options, else the plan's recommendation.
    private async Task<IReadOnlyList<ExpectedTestChange>> ExpectedTestChangesAsync(IReadOnlyList<ArtifactRef> inputs, CancellationToken ct)
    {
        ArtifactRef? planRef = inputs.FirstOrDefault(i => i.Type == ArtifactTypes.PlanOptions);
        if (planRef is null) return [];
        JsonNode? plan = JsonNode.Parse(await artifacts.GetContentAsync(planRef, ct));
        string? optionId = plan?["recommended"]?.GetValue<string>();
        if (inputs.FirstOrDefault(i => i.Type == ArtifactTypes.GateDecision) is { } decisionRef &&
            JsonNode.Parse(await artifacts.GetContentAsync(decisionRef, ct))?["optionId"] is JsonValue chosen)
            optionId = chosen.GetValue<string>();
        JsonNode? option = plan?["options"]?.AsArray().FirstOrDefault(o => o?["id"]?.GetValue<string>() == optionId);
        return option?["expectedTestChanges"]?.AsArray()
            .Select(c => new ExpectedTestChange(c?["test"]?.GetValue<string>() ?? "", c?["oldExpected"]?.GetValue<string>() ?? "", c?["newExpected"]?.GetValue<string>() ?? ""))
            .Where(c => c.OldExpected.Length > 0 && c.NewExpected.Length > 0).ToList() ?? [];
    }

    private async Task<(List<ContentBlockParam> Content, long Chars)> FirstTurnAsync(AgentRunInput input, AgentDefinition agent, AgentBudget budget, int attempt, CancellationToken ct)
    {
        RenderedInputs rendered = await new ArtifactRenderer(artifacts, logger).RenderAsync([.. input.Inputs, .. input.Feedback], ct);
        var content = rendered.Blocks;
        long chars = rendered.Characters;
        if (input.HandoffNotesRef is { } notesRef &&
            JsonNode.Parse(await artifacts.GetContentAsync(notesRef, ct))?["handoffNotes"]?.GetValue<string>() is { } raw)
        {
            (string notes, _) = HandoffScreen.Screen(raw);
            if (notes.Length > 0)
            {
                string fenced = Spotlighting.Wrap("artifact:handoff-notes", notesRef.Id, notes);
                content.Add(new TextBlockParam { Text = fenced });
                chars += fenced.Length;
            }
        }
        var task = new StringBuilder()
            .Append($"Agent run {input.AgentRunId}, attempt {attempt}. Repository {input.Pin.Repo.FullName()} at {input.Pin.BaseSha} (branch {input.Pin.BaseBranch}).\n")
            .Append($"Budget: {budget.ToolCalls} tool calls, {budget.InputTokens} cumulative input tokens, {budget.WallClock.TotalMinutes} minutes, ${budget.Usd}.\n");
        if (agent.Kind == AgentKind.Implementer)
        {
            task.Append($"Approved scope (explicit files): {string.Join(", ", input.ApprovedScope)}\n")
                .Append($"Declared new files: {string.Join(", ", input.NewFiles)}\n")
                .Append($"Planned new dependencies: {string.Join(", ", input.PlannedDependencies)}\n")
                .Append($"Approved tier: {input.ApprovedTier}\n");
        }
        task.Append($"Finish by calling {agent.SubmitTool} exactly once.");
        content.Add(new TextBlockParam { Text = task.ToString() });
        return (content, chars + task.Length);
    }

    private static ManifestProducer Producer(AgentRunInput input, AgentBundle bundle) =>
        new("agent", bundle.Definition.Name, bundle.Version, Model: AgentCatalog.Model,
            Effort: input.Effort.ToString().ToLowerInvariant(), PromptSha256: bundle.PromptSha256, ConfigSnapshot: input.ConfigSnapshot.Id);

    // The screened notes (Section 5.1) as agent.handoff; the next attempt's AgentRunInput.HandoffNotesRef points here.
    private async Task<ArtifactRef?> WriteHandoffAsync(AgentRunInput input, ManifestProducer producer, HarnessOutcome outcome, CancellationToken ct)
    {
        if (outcome.HandoffNotes.Length == 0) return null;
        var body = new JsonObject { ["agentRunId"] = input.AgentRunId, ["agent"] = producer.Name, ["handoffNotes"] = outcome.HandoffNotes };
        var write = new ArtifactWrite(input.Scope, ArtifactTypes.AgentHandoff, producer, time.GetUtcNow(), [outcome.Checkpoint]);
        return (await artifacts.PutAsync(write, Encoding.UTF8.GetBytes(body.ToJsonString(ArtifactJson.Options)), ct)).Ref;
    }

    private async Task<(ArtifactRef? Output, ArtifactRef? Result)> WriteOutputsAsync(AgentKind kind, AgentRunInput input, ManifestProducer producer,
        HarnessOutcome outcome, ISandboxGateway sandbox, CallContext context, CancellationToken ct)
    {
        async Task<ArtifactRef> Put(string type, byte[] body) =>
            (await artifacts.PutAsync(new ArtifactWrite(input.Scope, type, producer, time.GetUtcNow(), input.Inputs), body, ct)).Ref;

        switch (kind)
        {
            case AgentKind.Investigator:
            case AgentKind.ImpactAnalyst:
            {
                JsonObject report = outcome.Submitted is { } submitted ? JsonNode.Parse(submitted.GetRawText())!.AsObject() : new JsonObject { ["status"] = "incomplete" };
                report["handoffNotes"] = outcome.HandoffNotes;
                EvidenceQuotes.AttachTo(report, outcome.Evidence);
                report["evidence"] = JsonSerializer.SerializeToNode(outcome.Evidence, ArtifactJson.Options);
                report["turns"] = outcome.Counters.Turns;
                report["toolCalls"] = outcome.Counters.ToolCalls;
                string type = kind == AgentKind.Investigator ? ArtifactTypes.InvestigationReport : ArtifactTypes.ImpactAnalysis;
                return (await Put(type, Encoding.UTF8.GetBytes(report.ToJsonString(ArtifactJson.Options))), null);
            }
            case AgentKind.Reproducer:
            {
                byte[] patch = (await sandbox.CaptureWorkspacePatchAsync(new CapturePatchRequest { Context = context }, ct)).Patch.ToByteArray();
                return (patch.Length > 0 ? await Put(ArtifactTypes.ReproPatch, patch) : null, null);
            }
            default:
            {
                byte[] patch = (await sandbox.CaptureWorkspacePatchAsync(new CapturePatchRequest { Context = context }, ct)).Patch.ToByteArray();
                int filesChanged = patch.Length == 0 ? 0 : UnifiedDiffParser.Parse(Encoding.UTF8.GetString(patch)).Files.Count;
                var result = new JsonObject
                {
                    ["status"] = ImplStatus(outcome.Status),
                    ["budget"] = new JsonObject
                    {
                        ["turns"] = outcome.Counters.Turns, ["toolCalls"] = outcome.Counters.ToolCalls, ["inputTokens"] = outcome.Counters.InputTokens,
                        ["costUsd"] = outcome.Counters.CostUsd, ["elapsedMs"] = outcome.Counters.ElapsedMs, ["stop"] = outcome.BudgetStop?.ToString(),
                    },
                    ["filesChanged"] = filesChanged,
                    ["tests"] = outcome.Submitted is { } submitted && submitted.TryGetProperty("tests", out JsonElement tests) ? JsonNode.Parse(tests.GetRawText()) : null,
                    ["policyDenials"] = new JsonArray(outcome.DenialReasons.Select(r => (JsonNode?)r).ToArray()),
                    ["requestedScopePaths"] = new JsonArray(outcome.ScopePaths.Select(p => (JsonNode?)p).ToArray()),
                    ["handoffNotes"] = outcome.HandoffNotes,
                };
                return (null, await Put(ArtifactTypes.ImplResult, Encoding.UTF8.GetBytes(result.ToJsonString(ArtifactJson.Options))));
            }
        }
    }

    private static string ImplStatus(AgentRunStatus status) => status switch
    {
        AgentRunStatus.Completed => "done",
        AgentRunStatus.ScopeChangeRequested => "scope_change",
        AgentRunStatus.Blocked => "blocked",
        AgentRunStatus.BudgetExhausted => "budget_exhausted",
        AgentRunStatus.InjectionSuspected => "injection_suspected",
        _ => "incomplete",
    };

    private static AgentBudget Tighter(AgentBudget a, AgentBudget b) => new(
        Math.Min(a.ToolCalls, b.ToolCalls), Math.Min(a.InputTokens, b.InputTokens), a.WallClock < b.WallClock ? a.WallClock : b.WallClock, Math.Min(a.Usd, b.Usd));
}
