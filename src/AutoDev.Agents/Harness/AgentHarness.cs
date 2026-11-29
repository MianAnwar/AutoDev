using System.Diagnostics;
using System.Text.Json;
using Anthropic.Models.Messages;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Activities.LlmSteps.Config;
using AutoDev.Activities.LlmSteps.Prompting;
using AutoDev.Activities.LlmSteps.Steps;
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
using AutoDev.Data.Budget;
using AutoDev.Data.Checkpoints;
using AutoDev.Observability;
using AutoDev.Sandbox.Protocol;
using Grpc.Core;
using RpcException = Grpc.Core.RpcException;
using Microsoft.Extensions.Logging;
using Temporalio.Exceptions;

namespace AutoDev.Agents.Harness;

/// <summary>
/// The bounded tool-use loop of spec Section 5.4. Each turn: (1) kill switch and projected budget caps; (2) one streamed
/// Messages call with the activity's token, its worst case reserved in the ledger; (3) the stop reason (refusal is a
/// typed outcome, max_tokens a failed turn); (4) the reply rebuilt as params with thinking signatures; (5) every
/// <c>tool_use</c> through the PEP; (6) allowed tools through <c>sandboxd</c>, exactly one result per call; (7) the
/// append-only transcript; (8) a checkpoint If-Match on (agentRunId, attempt, turn); (9) heartbeat details pointing at
/// it. A background pump heartbeats every 30 s throughout. Spend and rate limits checkpoint first, then fail. A retried
/// attempt resumes from the checkpoint and re-acquires its sandbox through <see cref="ISandboxBinder"/>.
/// <para>
/// Parallel tool use is off (<c>tool_choice</c> auto with <c>disable_parallel_tool_use</c>), and every tool call is
/// checked again on its own (finding HYG-8): the kill switch (<c>kill_switch</c>), the tool-call cap, and the wall clock
/// plus the command timeout for an execute (<c>budget</c>). Before each execute the counters, elapsed wall clock
/// included, are checkpointed, so a retry after a long command does not reset the wall clock.
/// </para>
/// </summary>
public sealed class AgentHarness(
    ILlmClient llm,
    IBudgetLedger budget,
    IArtifactStore artifacts,
    ICheckpointStore pointers,
    KillSwitchGate killSwitches,
    ISandboxBinder binder,
    TimeProvider time,
    ILogger<AgentHarness> logger)
{
    private readonly ILlmClient _llm = llm;
    private readonly IBudgetLedger _budget = budget;
    private readonly IArtifactStore _artifacts = artifacts;
    private readonly ICheckpointStore _pointers = pointers;
    private readonly KillSwitchGate _killSwitches = killSwitches;
    private readonly ISandboxBinder _binder = binder;
    private readonly TimeProvider _time = time;
    private readonly ILogger<AgentHarness> _logger = logger;

    private static readonly IReadOnlyDictionary<string, FieldLimit> SubmitLimits = new Dictionary<string, FieldLimit>
    {
        ["$.handoffNotes"] = new() { MaxLength = AgentCatalog.HandoffNotesMaxChars },
        ["$.testNames"] = new() { MaxItems = ReproTestNames.MaxNames },
        ["$.testNames[]"] = new() { MaxLength = ReproTestNames.MaxLength },
    };

    /// <summary>Runs (or resumes) the agent until it submits, stops on a budget, or fails.</summary>
    public async Task<HarnessOutcome> RunAsync(HarnessRequest request, ISandboxGatewayFactory sandboxes, SandboxCallContexts contexts, Action<object?> heartbeat, CancellationToken ct)
    {
        try
        {
            return await RunCoreAsync(request, sandboxes, contexts, heartbeat, ct);
        }
        catch (StaleAttemptException)
        {
            throw new ApplicationFailureException("Attempt superseded", errorType: ErrorTypes.StaleAttempt, nonRetryable: true);
        }
    }

    private async Task<HarnessOutcome> RunCoreAsync(HarnessRequest request, ISandboxGatewayFactory sandboxes, SandboxCallContexts contexts, Action<object?> heartbeat, CancellationToken ct)
    {
        var run = new Run(this, request, contexts);
        await run.LoadAsync(ct);
        SandboxLease lease = await _binder.BindAsync(run.ReacquireRequest(), ct);
        run.Attach(lease, sandboxes.For(lease));
        await using var pump = new HeartbeatPump(heartbeat, request.HeartbeatEvery, _time, run.CheckpointRef);
        run.Pump = pump;
        return await run.LoopAsync(ct);
    }

    /// <summary>The mutable state of one harness run.</summary>
    private sealed class Run(AgentHarness h, HarnessRequest request, SandboxCallContexts contexts)
    {
        private readonly AgentRunInput _input = request.Input;
        private readonly AgentDefinition _agent = request.Bundle.Definition;
        private readonly List<MessageParam> _messages = [];
        private readonly List<MessageParam> _unsaved = [];
        private readonly List<EvidenceRecord> _evidence = [];
        private readonly List<string> _denials = [];
        private readonly CheckpointManager _checkpoints = new(h._artifacts, h._pointers, h._time);
        private TranscriptWriter _transcript = null!;
        private ManifestProducer _producer = null!;
        private ToolDispatcher _dispatcher = null!;
        private AgentCounters _counters = new();
        private NoProgressDetector _noProgress = new();
        private bool _finishNudged, _budgetNudged, _workspaceDirty;
        private string _handoff = "";
        private SandboxLease _lease = request.Input.Sandbox;
        private ISandboxGateway _sandbox = null!;
        private ArtifactRef? _patchRef;
        private CheckpointDocument? _baseline;
        private long _startedAt, _baseElapsedMs;

        public HeartbeatPump Pump { get; set; } = null!;

        public ArtifactRef? CheckpointRef { get; private set; }

        private string AgentVersion => $"{_agent.Name}@{request.Bundle.Version}";

        public async Task LoadAsync(CancellationToken ct)
        {
            _producer = new ManifestProducer("agent", _agent.Name, request.Bundle.Version, Model: AgentCatalog.Model,
                Effort: _input.Effort.ToString().ToLowerInvariant(), PromptSha256: request.Bundle.PromptSha256, ConfigSnapshot: _input.ConfigSnapshot.Id);
            _transcript = new TranscriptWriter(h._artifacts, _input.Scope, _producer, h._time);

            if (await _checkpoints.LoadAsync(_input.AgentRunId, ct) is { } loaded)
            {
                CheckpointDocument doc = loaded.Document;
                _messages.AddRange(await TranscriptWriter.ReadAsync(h._artifacts, doc.TranscriptSegments, doc.TranscriptChainSha256, ct));
                if (_messages.Count != doc.MessageCount) throw new InvalidDataException("Transcript length does not match the checkpoint");
                _transcript.Restore(doc.TranscriptSegments, doc.TranscriptChainSha256, doc.MessageCount);
                _counters = doc.Counters;
                _noProgress = doc.NoProgress;
                _evidence.AddRange(doc.Evidence);
                _denials.AddRange(doc.DenialReasons);
                (_finishNudged, _budgetNudged, _handoff) = (doc.FinishNudged, doc.BudgetNudged, doc.HandoffNotes);
                _patchRef = doc.PatchRef;
                _lease = doc.Sandbox ?? _lease;
                _baseline = CheckpointManager.Copy(doc);
                CheckpointRef = loaded.Ref;
                AgentLog.Resumed(h._logger, _agent.Name, _input.AgentRunId, request.Attempt, doc.Turn);
            }
            else
            {
                Append(new UserMessageParam { Content = request.FirstTurnContent });
            }
            _baseElapsedMs = _counters.ElapsedMs;
            _startedAt = h._time.GetTimestamp();
        }

        /// <summary>Re-acquire request for this attempt: the last lease and workspace patch, in the agent's sandbox scope.</summary>
        public SandboxReacquireRequest ReacquireRequest() =>
            new(_input.Scope, _input.AgentRunId, _lease, request.Attempt, _input.Pin, _patchRef, request.Pep.MirrorEgressAllowed)
            {
                WritableScope = request.Pep.SandboxWritableScope(),
            };

        /// <summary>Uses <paramref name="lease"/>, now bound to this attempt, for every <c>sandboxd</c> call.</summary>
        public void Attach(SandboxLease lease, ISandboxGateway sandbox)
        {
            (_lease, _sandbox) = (lease, sandbox);
            _dispatcher = new ToolDispatcher(sandbox, Context, request.Pep.Paths);
        }

        public async Task<HarnessOutcome> LoopAsync(CancellationToken ct)
        {
            long pendingChars = 0;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                _counters.ElapsedMs = ElapsedMs();
                if (await h._killSwitches.AgentsStoppedAsync(_input.Scope.Tenant, _input.Pin.Repo, AgentVersion, ct))
                {
                    await SaveAsync(ct);
                    throw new ApplicationFailureException("Kill switch engaged", errorType: ErrorTypes.KillSwitchEngaged, nonRetryable: true);
                }

                TurnEstimate next = BudgetGuard.Estimate(_counters, request.FirstTurnChars, pendingChars);
                if (BudgetGuard.Check(_counters, request.Budget, next) is { } stop)
                {
                    AutoDevTelemetry.AgentBudgetStops.Add(1, new(MetricLabels.Agent, _agent.Name), new(MetricLabels.Budget, BudgetGuard.Label(stop)));
                    AgentLog.BudgetStop(h._logger, _agent.Name, _input.AgentRunId, BudgetGuard.Label(stop));
                    return await EndAsync(AgentRunStatus.BudgetExhausted, null, [], stop, null, ct);
                }

                using Activity? turnSpan = AutoDevTelemetry.Source.StartActivity(SpanNames.AgentTurn);
                turnSpan?.SetTag(TelemetryAttributes.Turn, _counters.Turns + 1);
                Message response = await CallModelAsync(next, ct);
                string? stopReason = response.StopReason?.Raw();
                turnSpan?.SetTag(TelemetryAttributes.StopReason, stopReason);

                if (stopReason == "refusal")
                    return await EndAsync(AgentRunStatus.Refused, null, [], null, response.StopDetails?.Category?.Raw() ?? "unknown", ct);

                if (stopReason == "max_tokens")
                {
                    // A failed turn: the truncated reply never enters the history.
                    if (++_counters.FailedTurns >= 2) return await EndAsync(AgentRunStatus.Incomplete, null, [], null, null, ct);
                    if (!_messages[^1].Value!.GetType().Name.StartsWith("System", StringComparison.Ordinal))
                        Append(new SystemMessageParam { Content = "Your last reply hit the output limit. Keep replies short and call one tool at a time." });
                    await SaveAsync(ct);
                    continue;
                }
                _counters.FailedTurns = 0;
                Append(new AssistantMessageParam { Content = ToParams(response.Content) });

                var toolUses = response.Content.Select(b => b.Value).OfType<ToolUseBlock>().ToList();
                if (toolUses.Count == 0)
                {
                    if (_finishNudged)
                    {
                        await SaveAsync(ct);
                        throw new ApplicationFailureException("Agent ended without submitting", errorType: ErrorTypes.NoFinish, nonRetryable: true);
                    }
                    _finishNudged = true;
                    Append(new UserMessageParam { Content = $"You ended your turn without calling {_agent.SubmitTool}." });
                    Append(new SystemMessageParam { Content = $"Call {_agent.SubmitTool} now; use status incomplete if needed." });
                    await SaveAsync(ct);
                    continue;
                }

                var results = new List<ContentBlockParam>();
                Terminal? terminal = null;
                foreach (ToolUseBlock toolUse in toolUses)
                {
                    (ToolResultBlockParam result, Terminal? ended) = terminal is null
                        ? await ExecuteToolAsync(toolUse, ct)
                        : (new ToolResultBlockParam { ToolUseID = toolUse.ID, Content = "Not executed: the run already finished.", IsError = true }, null);
                    results.Add(result);
                    terminal ??= ended;
                }
                Append(new UserMessageParam { Content = results });
                pendingChars = results.Sum(r => r.TryPickToolResult(out ToolResultBlockParam? t) ? t.Content?.Json.GetRawText().Length ?? 0 : 0);

                if (terminal is null && !_budgetNudged && BudgetGuard.NearLimit(_counters, request.Budget))
                {
                    _budgetNudged = true;
                    Append(new SystemMessageParam { Content = "You are near your budget. Finish and submit now; status incomplete is allowed; include hand-off notes." });
                }

                if (terminal is not null) return await EndAsync(terminal.Status, terminal.Submitted, terminal.ScopePaths, null, null, ct);
                await SaveAsync(ct);
            }
        }

        private async Task<Message> CallModelAsync(TurnEstimate next, CancellationToken ct)
        {
            var reservation = new BudgetReservation(_input.Scope.Tenant, _input.Scope.CaseId, _agent.Name,
                $"{_input.Scope.CaseId}:{_input.AgentRunId}:a{request.Attempt}:t{_counters.Turns + 1}",
                Pricing.ReservationUsd(next.InputTokens, AgentCatalog.MaxTokensPerTurn), LlmLane.P2, h._time.GetUtcNow());
            BudgetHold hold;
            try
            {
                hold = await h._budget.ReserveAsync(reservation, ct);
            }
            catch (Exception ex) when (ex is BudgetExceededException or BudgetPausedException)
            {
                await SaveAsync(ct);
                string type = ex is BudgetExceededException exceeded ? exceeded.ErrorType : ((BudgetPausedException)ex).ErrorType;
                throw new ApplicationFailureException("Budget denies the next turn", errorType: type, nonRetryable: true);
            }

            var message = new MessageCreateParams
            {
                Model = AgentCatalog.Model,
                MaxTokens = AgentCatalog.MaxTokensPerTurn,
                System = new List<TextBlockParam> { new() { Text = request.SystemText, CacheControl = new CacheControlEphemeral() } },
                Tools = request.Tools,
                // One tool_use per turn, so every call passes the per-call caps in order (finding HYG-8).
                ToolChoice = new ToolChoiceAuto { DisableParallelToolUse = true },
                OutputConfig = new OutputConfig { Effort = EffortMap.ToSdk(_input.Effort) },
                Messages = _messages.ToList(),
                CacheControl = new CacheControlEphemeral(),
            };
            var options = new LlmCallOptions(Identifiers.ConversationId(_input.Scope.CaseId, PhaseOf(_agent.Kind), _input.Scope.AttemptLabel, _agent.Name),
                Stream: true, null, LlmLane.P2, _input.Scope.CaseId, _agent.Name);
            long started = h._time.GetTimestamp();
            Message response;
            try
            {
                response = await h._llm.CreateMessageAsync(message, options, ct);
            }
            catch (LlmCallException failure)
            {
                if (failure.Kind != LlmFailureKind.Transient) await h._budget.ReleaseAsync(hold, h._time.GetUtcNow(), CancellationToken.None);
                await SaveAsync(ct);
                if (failure.Kind is LlmFailureKind.RateLimited or LlmFailureKind.Transient)
                    AgentLog.RetryableFailure(h._logger, _agent.Name, _input.AgentRunId, _counters.Turns, failure.ErrorType);
                throw ClaudeFailures.ToApplicationFailure(failure);
            }

            UsageCost cost = UsageMath.Cost(response.Usage, AgentCatalog.Model, response.ID);
            await h._budget.CommitAsync(hold, cost, h._time.GetUtcNow(), CancellationToken.None);
            long input = UsageMath.SpanInputTokens(cost);
            _counters.Turns++;
            _counters.InputTokens += input;
            _counters.CostUsd += cost.Usd;
            _counters.LastTurnInputTokens = input;
            _counters.LastTurnOutputTokens = cost.OutputTokens;
            _counters.LastTurnCostUsd = cost.Usd;
            _counters.LastTurnMs = (long)h._time.GetElapsedTime(started).TotalMilliseconds;
            return response;
        }

        private async Task<(ToolResultBlockParam Result, Terminal? Ended)> ExecuteToolAsync(ToolUseBlock toolUse, CancellationToken ct)
        {
            using Activity? span = AutoDevTelemetry.Source.StartActivity(SpanNames.ExecuteTool(toolUse.Name));
            span?.SetTag(TelemetryAttributes.GenAiOperationName, "execute_tool");
            span?.SetTag(TelemetryAttributes.GenAiToolName, toolUse.Name);
            span?.SetTag(TelemetryAttributes.GenAiToolCallId, toolUse.ID);
            span?.SetTag(TelemetryAttributes.GenAiToolType, "function");

            // The caps hold per call, not only per turn: a call that is not run is not counted (spec Sections 5.3 and 5.4).
            if (await StopsBeforeCallAsync(toolUse.Name, ct) is { } stopped)
            {
                span?.SetTag(TelemetryAttributes.ToolDecision, "deny");
                span?.SetTag(TelemetryAttributes.ToolDenyReason, stopped.Reason);
                AutoDevTelemetry.AgentToolCalls.Add(1, new(MetricLabels.Agent, _agent.Name), new(MetricLabels.Tool, toolUse.Name), new(MetricLabels.Decision, "deny"));
                AgentLog.ToolDenied(h._logger, _agent.Name, _counters.Turns, toolUse.Name, stopped.Reason!, _counters.PolicyDenials);
                return (Error(toolUse.ID, $"Not run ({stopped.Reason}): {stopped.Guidance}"), null);
            }
            _counters.ToolCalls++;

            var input = new ToolInput(toolUse.Input);
            PepDecision decision = await PolicyEnforcementPoint.EvaluateAsync(toolUse.Name, input, request.Pep, path => ReadExistingAsync(path, ct));
            span?.SetTag(TelemetryAttributes.ToolDecision, decision.Allowed ? "allow" : "deny");
            AutoDevTelemetry.AgentToolCalls.Add(1, new(MetricLabels.Agent, _agent.Name), new(MetricLabels.Tool, toolUse.Name),
                new(MetricLabels.Decision, decision.Allowed ? "allow" : "deny"));

            if (!decision.Allowed)
            {
                _counters.PolicyDenials++;
                _denials.Add(decision.Reason!);
                span?.SetTag(TelemetryAttributes.ToolDenyReason, decision.Reason);
                if (decision.Reason is DenyReasons.ProtectedPath or DenyReasons.TestWeakening or DenyReasons.AssertionChanged or DenyReasons.EgressDenied)
                    AutoDevTelemetry.GuardrailEvents.Add(1, new KeyValuePair<string, object?>(MetricLabels.Type, decision.Reason));
                AgentLog.ToolDenied(h._logger, _agent.Name, _counters.Turns, toolUse.Name, decision.Reason!, _counters.PolicyDenials);
                Terminal? suspected = null;
                if (_counters.PolicyDenials >= AgentCatalog.PolicyDenialLimit)
                {
                    AutoDevTelemetry.GuardrailEvents.Add(1, new KeyValuePair<string, object?>(MetricLabels.Type, "injection_suspected"));
                    suspected = new Terminal(AgentRunStatus.InjectionSuspected, null, []);
                }
                return (Error(toolUse.ID, $"Denied ({decision.Reason}): {decision.Guidance}"), suspected);
            }
            AgentLog.ToolAllowed(h._logger, _agent.Name, _counters.Turns, toolUse.Name);

            if (toolUse.Name == _agent.SubmitTool) return Submit(toolUse, input);
            if (toolUse.Name == ToolNames.RecordEvidence) return (await RecordEvidenceAsync(toolUse.ID, input, ct), null);
            if (toolUse.Name == ToolNames.RequestScopeChange)
                return (Ok(toolUse.ID, "scope change requested; the run ends here"), new Terminal(AgentRunStatus.ScopeChangeRequested, null, input.Strings("paths")));

            if (ToolNames.IsExecute(toolUse.Name)) await PersistCountersAsync(ct);
            ToolInput effective = decision.Argv is { } argv ? input.With("argv", argv) : input;
            ToolExecution execution;
            try
            {
                using Activity? exec = ToolNames.IsExecute(toolUse.Name) ? AutoDevTelemetry.Source.StartActivity(SpanNames.SandboxExec, ActivityKind.Client) : null;
                exec?.SetTag(TelemetryAttributes.SandboxId, _lease.SandboxId);
                execution = await _dispatcher.ExecuteAsync(toolUse.Name, effective, ct);
                exec?.SetTag(TelemetryAttributes.ExecArgv0, execution.Argv0);
                exec?.SetTag(TelemetryAttributes.ExecExitCode, execution.ExitCode);
            }
            catch (RpcException rpc) when (rpc.StatusCode == StatusCode.FailedPrecondition)
            {
                throw new StaleAttemptException("sandboxd");
            }
            catch (RpcException rpc) when (rpc.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument or StatusCode.OutOfRange or StatusCode.AlreadyExists)
            {
                return (Error(toolUse.ID, $"error: {rpc.StatusCode}"), null);
            }

            Terminal? blocked = null;
            if (execution.WorkspaceChanged)
            {
                _noProgress.WorkspaceChanged();
                _workspaceDirty = true;
            }
            if (ToolNames.IsExecute(toolUse.Name) && _noProgress.Executed(toolUse.Name, input.Canonical())) blocked = new Terminal(AgentRunStatus.Blocked, null, []);
            if (execution.FailingTests is { } failing && _noProgress.TestsRan(failing)) blocked = new Terminal(AgentRunStatus.Blocked, null, []);
            var result = new ToolResultBlockParam
            {
                ToolUseID = toolUse.ID,
                Content = Spotlighting.Fence($"tool:{toolUse.Name}", toolUse.ID, execution.Output),
                IsError = execution.IsError,
            };
            return (result, blocked);
        }

        // Kill switch first, then the tool-call cap and the wall clock plus the command timeout for an execute. The submit
        // and scope-change tools only end the run, so a spent budget never blocks them.
        private async Task<PepDecision?> StopsBeforeCallAsync(string tool, CancellationToken ct)
        {
            if (await h._killSwitches.AgentsStoppedAsync(_input.Scope.Tenant, _input.Pin.Repo, AgentVersion, ct))
                return PepDecision.Deny(DenyReasons.KillSwitch, "AutoDev agents are stopped; the run ends now.");
            if (tool == _agent.SubmitTool || tool == ToolNames.RequestScopeChange) return null;
            _counters.ElapsedMs = ElapsedMs();
            if (_counters.ToolCalls >= request.Budget.ToolCalls)
                return PepDecision.Deny(DenyReasons.Budget, $"the tool-call budget is spent; call {_agent.SubmitTool} now (status incomplete is allowed).");
            TimeSpan needs = ToolNames.IsExecute(tool) ? AgentCatalog.CommandTimeout : TimeSpan.Zero;
            if (_counters.Elapsed + needs > request.Budget.WallClock)
                return PepDecision.Deny(DenyReasons.Budget, $"not enough wall clock is left for this call; call {_agent.SubmitTool} now (status incomplete is allowed).");
            return null;
        }

        // Before a long execute: checkpoint the counters (elapsed wall clock above all) with the transcript at its last
        // complete point. The in-flight assistant turn and the harness state that goes with it stay as last saved, so a
        // retried attempt resumes consistently and re-runs this turn, with the time and spend already used counted.
        private async Task PersistCountersAsync(CancellationToken ct)
        {
            _counters.ElapsedMs = ElapsedMs();
            if (_unsaved.Count > 1)
            {
                await _transcript.AppendAsync(_counters.Turns, _unsaved.GetRange(0, _unsaved.Count - 1), ct);
                _unsaved.RemoveRange(0, _unsaved.Count - 1);
            }
            CheckpointDocument document = (_baseline is null ? Document(evidence: [], denials: [], patch: null, new NoProgressDetector(), false, false, "")
                : CheckpointManager.Copy(_baseline)) with
            {
                AgentRunId = _input.AgentRunId,
                Attempt = request.Attempt,
                Turn = _counters.Turns,
                TranscriptSegments = _transcript.Segments.ToList(),
                TranscriptChainSha256 = _transcript.Chain,
                MessageCount = _transcript.MessageCount,
                Counters = _counters,
                Sandbox = _lease,
            };
            CheckpointRef = await _checkpoints.SaveAsync(_input.Scope, _producer, document, ct);
            if (Pump is not null) Pump.Details = CheckpointRef;
        }

        private long ElapsedMs() => _baseElapsedMs + (long)h._time.GetElapsedTime(_startedAt).TotalMilliseconds;

        // The cited lines are read back through sandboxd and hashed, so ValidateEvidence can check the quote at the pinned
        // SHA; a range that does not exist is sent back instead of being recorded.
        private async Task<ToolResultBlockParam> RecordEvidenceAsync(string toolUseId, ToolInput input, CancellationToken ct)
        {
            string id = input.String("id") ?? "", path = input.String("path") ?? "", lines = input.String("lines") ?? "";
            if (!EvidenceQuotes.TryParseLines(lines, out int start, out int end) || end - start >= AgentCatalog.ReadFileMaxLines)
                return Error(toolUseId, $"Not recorded: lines must be a range such as 40-52, at most {AgentCatalog.ReadFileMaxLines} lines");
            ReadFileReply reply;
            try
            {
                reply = await _sandbox.ReadFileAsync(new ReadFileRequest { Context = Context(), Path = path, StartLine = start, EndLine = end }, ct);
            }
            catch (RpcException rpc) when (rpc.StatusCode is StatusCode.NotFound or StatusCode.InvalidArgument or StatusCode.OutOfRange)
            {
                return Error(toolUseId, $"Not recorded: lines {start}-{end} of {path} cannot be read ({rpc.StatusCode})");
            }
            catch (RpcException rpc) when (rpc.StatusCode == StatusCode.FailedPrecondition)
            {
                throw new StaleAttemptException("sandboxd");
            }
            if (reply.StartLine != start || reply.EndLine != end)
                return Error(toolUseId, $"Not recorded: {path} has {reply.TotalLines} lines; cite lines that exist");
            _evidence.Add(new EvidenceRecord(id, path, lines, input.String("claim") ?? "", EvidenceQuotes.Sha256(reply.Content)));
            return Ok(toolUseId, $"recorded evidence {id}");
        }

        private (ToolResultBlockParam, Terminal?) Submit(ToolUseBlock toolUse, ToolInput input)
        {
            JsonElement submitted = JsonSerializer.SerializeToElement(input.Raw);
            var schema = request.Bundle.SubmitSchema.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
            IReadOnlyList<string> violations = StepOutputValidator.Validate(submitted, schema, SubmitLimits);
            if (input.Strings("testNames").Any(name => !ReproTestNames.IsValid(name)))
                violations = [.. violations, "$.testNames: fully qualified test method names only (Namespace.Class.Method)"];
            if (violations.Count > 0) return (Error(toolUse.ID, "Invalid submission; fix these fields and submit again: " + string.Join("; ", violations)), null);

            (string notes, bool flagged) = HandoffScreen.Screen(input.String("handoffNotes"));
            if (flagged) AutoDevTelemetry.GuardrailEvents.Add(1, new KeyValuePair<string, object?>(MetricLabels.Type, "injection"));
            _handoff = notes;
            AgentRunStatus status = SubmitStatuses.For(_agent.Kind, input.String("status"));
            return (Ok(toolUse.ID, "submitted"), new Terminal(status, submitted, []));
        }

        private async Task<HarnessOutcome> EndAsync(AgentRunStatus status, JsonElement? submitted, IReadOnlyList<string> scopePaths,
            AgentBudgetStop? stop, string? refusal, CancellationToken ct)
        {
            ArtifactRef checkpoint = await SaveAsync(ct);
            return new HarnessOutcome(status, submitted, _evidence.ToList(), scopePaths, stop, refusal, _counters, _transcript.Segments.ToList(),
                checkpoint, _denials.ToList(), _handoff, _lease);
        }

        private async Task<ArtifactRef> SaveAsync(CancellationToken ct)
        {
            _counters.ElapsedMs = ElapsedMs();
            if (_unsaved.Count > 0)
            {
                await _transcript.AppendAsync(_counters.Turns, _unsaved.ToList(), ct);
                _unsaved.Clear();
            }
            if (_workspaceDirty)
            {
                // The store is content-addressed, so an unchanged patch maps to the same artifact.
                PatchReply patch = await _sandbox.CaptureWorkspacePatchAsync(new CapturePatchRequest { Context = Context() }, ct);
                var write = new ArtifactWrite(_input.Scope, ArtifactTypes.AgentWorkspacePatch, _producer, h._time.GetUtcNow(), DataClass: DataClasses.InternalCode);
                _patchRef = patch.Patch.IsEmpty ? null : (await h._artifacts.PutAsync(write, patch.Patch.Memory, ct)).Ref;
                _workspaceDirty = false;
            }
            CheckpointDocument document = Document(_evidence.ToList(), _denials.ToList(), _patchRef, _noProgress, _finishNudged, _budgetNudged, _handoff);
            CheckpointRef = await _checkpoints.SaveAsync(_input.Scope, _producer, document, ct);
            _baseline = CheckpointManager.Copy(document);
            if (Pump is not null) Pump.Details = CheckpointRef;
            return CheckpointRef;
        }

        private CheckpointDocument Document(IReadOnlyList<EvidenceRecord> evidence, IReadOnlyList<string> denials, ArtifactRef? patch,
            NoProgressDetector noProgress, bool finishNudged, bool budgetNudged, string handoff) => new()
        {
            AgentRunId = _input.AgentRunId,
            Attempt = request.Attempt,
            Turn = _counters.Turns,
            TranscriptSegments = _transcript.Segments.ToList(),
            TranscriptChainSha256 = _transcript.Chain,
            MessageCount = _transcript.MessageCount,
            Counters = _counters,
            ServedModel = AgentCatalog.Model,
            PatchRef = patch,
            Sandbox = _lease,
            Evidence = evidence,
            DenialReasons = denials,
            FinishNudged = finishNudged,
            BudgetNudged = budgetNudged,
            NoProgress = noProgress,
            HandoffNotes = handoff,
        };

        private async Task<string?> ReadExistingAsync(string path, CancellationToken ct)
        {
            try
            {
                var lines = new List<string>();
                int start = 1;
                while (true)
                {
                    ReadFileReply reply = await _sandbox.ReadFileAsync(new ReadFileRequest
                        { Context = Context(), Path = path, StartLine = start, EndLine = start + AgentCatalog.ReadFileMaxLines - 1 }, ct);
                    lines.Add(reply.Content);
                    if (reply.EndLine >= reply.TotalLines || reply.EndLine < start) return string.Join('\n', lines);
                    start = reply.EndLine + 1;
                }
            }
            catch (RpcException rpc) when (rpc.StatusCode == StatusCode.NotFound)
            {
                return null;
            }
            catch (RpcException rpc) when (rpc.StatusCode == StatusCode.FailedPrecondition)
            {
                throw new StaleAttemptException("sandboxd");
            }
        }

        private void Append(MessageParam message)
        {
            _messages.Add(message);
            _unsaved.Add(message);
        }

        private CallContext Context() => contexts.For(_lease, _input.AgentRunId, request.Attempt);

        private static ToolResultBlockParam Ok(string id, string text) => new() { ToolUseID = id, Content = text };

        private static ToolResultBlockParam Error(string id, string text) => new() { ToolUseID = id, Content = text, IsError = true };

        private static PhaseKind PhaseOf(AgentKind agent) => agent == AgentKind.Implementer ? PhaseKind.Implement : PhaseKind.Investigate;

        // Rebuild each ContentBlock as its *Param, keeping ThinkingBlock.Signature (spec Section 5.4 step 4).
        private static List<ContentBlockParam> ToParams(IReadOnlyList<ContentBlock> content)
        {
            var blocks = new List<ContentBlockParam>();
            foreach (ContentBlock block in content)
            {
                if (block.TryPickThinking(out ThinkingBlock? thinking)) blocks.Add(new ThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature });
                else if (block.TryPickRedactedThinking(out RedactedThinkingBlock? redacted)) blocks.Add(new RedactedThinkingBlockParam { Data = redacted.Data });
                else if (block.TryPickText(out TextBlock? text)) blocks.Add(new TextBlockParam { Text = text.Text });
                else if (block.TryPickToolUse(out ToolUseBlock? toolUse)) blocks.Add(new ToolUseBlockParam { ID = toolUse.ID, Name = toolUse.Name, Input = toolUse.Input });
            }
            return blocks;
        }
    }

    private sealed record Terminal(AgentRunStatus Status, JsonElement? Submitted, IReadOnlyList<string> ScopePaths);
}
