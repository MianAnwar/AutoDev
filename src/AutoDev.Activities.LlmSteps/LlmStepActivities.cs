using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Anthropic.Models.Messages;
using AutoDev.Activities.LlmSteps.Claude;
using AutoDev.Activities.LlmSteps.Config;
using AutoDev.Activities.LlmSteps.Prompting;
using AutoDev.Activities.LlmSteps.Steps;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Budget;
using AutoDev.Data.Idempotency;
using AutoDev.Observability;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Temporalio.Activities;
using Temporalio.Exceptions;

namespace AutoDev.Activities.LlmSteps;

/// <summary>
/// <c>RunLlmStep</c> on <c>autodev.llm</c>: the Section 11.4 reference activity ported to Anthropic 13.12.0. One
/// schema-bound call per step: idempotent by <c>{caseId}:{phase}:a{attempt}:{step}:{inputSha256}</c>, input capped
/// before the call, the worst case reserved in the budget ledger and committed from <c>Usage</c>, untrusted inputs
/// spotlighted behind a cached trusted prefix, the full exchange kept as a restricted <c>llm.exchange</c> artifact
/// (never in telemetry), and Claude failures mapped as Sections 10.3 and 11.6 require.
/// </summary>
public sealed class LlmStepActivities(
    ILlmClient llm,
    IConfigBundleSource config,
    IArtifactStore artifacts,
    IBudgetLedger budget,
    IIdempotencyStore idempotency,
    StepOutputProcessor outputs,
    IOptions<LlmOptions> options,
    TimeProvider time,
    ILogger<LlmStepActivities> logger) : ILlmStepActivities
{
    private static readonly TimeSpan IdempotencyRetention = TimeSpan.FromDays(400);

    /// <inheritdoc />
    public async Task<LlmStepResult> RunLlmStepAsync(LlmStepInput input)
    {
        ActivityExecutionContext context = ActivityExecutionContext.Current;
        CancellationToken ct = context.CancellationToken;
        string key = input.IdempotencyKey();

        // A retry after success returns the stored artifact and spends no tokens.
        if (await idempotency.TryGetAsync<LlmStepResult>(key, ct) is { } stored)
        {
            LlmStepLog.FromStore(logger, input.Step, input.CaseId);
            return stored with { FromStore = true, CostUsd = 0m };
        }

        StepBundle step = config.Current.Step(input.Step, input.StepVersion);
        LlmStepDefinition definition = step.Definition;
        using Activity? span = AutoDevTelemetry.Source.StartActivity(SpanNames.LlmStep(input.Step));
        span?.SetTag(TelemetryAttributes.CaseId, input.CaseId);
        span?.SetTag(TelemetryAttributes.Effort, definition.Effort.ToString().ToLowerInvariant());
        span?.SetTag(TelemetryAttributes.StepVersion, step.Version);
        span?.SetTag(TelemetryAttributes.PromptSha256, step.PromptSha256[..8]);

        RenderedInputs rendered = await new ArtifactRenderer(artifacts, logger).RenderAsync(input.Inputs, ct);

        // Cumulative input cap, checked before the call: the reservation only covers MaxInputTokens.
        long estimate = TokenEstimator.FromCharacters(step.SystemText.Length + rendered.Characters + JsonSerializer.Serialize(step.Schema).Length);
        if (estimate > definition.MaxInputTokens())
            throw new ApplicationFailureException("Step input exceeds its token cap", errorType: ErrorTypes.BadRequest, nonRetryable: true);

        BudgetHold hold = await ReserveAsync(input, definition, key, context.Info.Attempt, ct);

        var request = new MessageCreateParams
        {
            Model = AgentCatalog.Model,
            MaxTokens = definition.MaxTokens,
            System = new List<TextBlockParam>
            {
                new() { Text = step.SystemText, CacheControl = new CacheControlEphemeral { Ttl = step.OneHourCache ? Ttl.Ttl1h : Ttl.Ttl5m } },
            },
            OutputConfig = new OutputConfig
            {
                Effort = EffortMap.ToSdk(definition.Effort),
                Format = new JsonOutputFormat { Schema = step.Schema },
            },
            Messages = [new UserMessageParam { Content = rendered.Blocks }],
        };
        var call = new LlmCallOptions(input.ConversationId(), definition.Streams(), definition.Streams() ? null : options.Value.StepRequestTimeout,
            definition.Lane, input.CaseId, input.Step);

        Message response;
        try
        {
            response = await llm.CreateMessageAsync(request, call, ct);
        }
        catch (LlmCallException failure)
        {
            Count(input.Step, failure.Kind switch { LlmFailureKind.SpendLimit => "spend_limit", LlmFailureKind.RateLimited => "429", _ => failure.StatusCode?.ToString() ?? "error" });
            // A rejected request bills nothing; a transient failure keeps its hold, committed in full later and reconciled.
            if (failure.Kind != LlmFailureKind.Transient) await budget.ReleaseAsync(hold, time.GetUtcNow(), CancellationToken.None);
            if (failure.Kind == LlmFailureKind.SpendLimit) LlmStepLog.SpendLimited(logger, input.Step, input.CaseId);
            if (failure.Kind == LlmFailureKind.RateLimited)
                LlmStepLog.RateLimited(logger, input.Step, input.CaseId, ClaudeFailures.NextRetryDelay(failure.RetryAfter).TotalSeconds);
            span?.SetTag(TelemetryAttributes.ErrorCode, failure.ErrorType);
            throw ClaudeFailures.ToApplicationFailure(failure);
        }

        UsageCost cost = UsageMath.Cost(response.Usage, AgentCatalog.Model, response.ID);
        await budget.CommitAsync(hold, cost, time.GetUtcNow(), CancellationToken.None);
        RecordUsage(input, cost);
        ArtifactRef exchange = await WriteExchangeAsync(input, request, response, cost, ct);

        string? stopReason = response.StopReason?.Raw();
        if (stopReason == "refusal")
        {
            string? category = response.StopDetails?.Category?.Raw();
            Count(input.Step, "refusal");
            AutoDevTelemetry.LlmRefusals.Add(1, new(MetricLabels.Step, input.Step), new(MetricLabels.Category, category ?? "unknown"));
            LlmStepLog.Refused(logger, input.Step, input.CaseId, category);
            var refused = new LlmStepResult(LlmStepStatus.Refused, exchange, [], cost.Usd, cost.CacheReadTokens, RefusalCategory: category);
            return await idempotency.PutIfAbsentAsync(key, "llm-step", refused, time.GetUtcNow(), time.GetUtcNow() + IdempotencyRetention, ct);
        }
        if (stopReason == "max_tokens")
        {
            Count(input.Step, "max_tokens");
            throw new ApplicationFailureException("Output truncated", errorType: ErrorTypes.SchemaInvalid, nonRetryable: true);
        }

        StepOutput produced = await ValidateAsync(input, step, response, ct);
        var written = new List<ArtifactRef>();
        for (int i = 0; i < produced.Artifacts.Count; i++)
        {
            StepArtifact artifact = produced.Artifacts[i];
            var write = new ArtifactWrite(input.Scope, artifact.Type,
                new ManifestProducer("llm-step", input.Step, step.Version, Model: AgentCatalog.Model,
                    Effort: definition.Effort.ToString().ToLowerInvariant(), PromptSha256: step.PromptSha256, ConfigSnapshot: input.ConfigSnapshot.Id),
                time.GetUtcNow(), artifact.Inputs ?? input.Inputs, Usage: i == 0 ? UsageMath.Manifest(cost) : null,
                DataClass: artifact.DataClass, Redaction: artifact.Redaction);
            written.Add((await artifacts.PutAsync(write, artifact.Content, ct)).Ref);
        }

        Count(input.Step, "ok");
        LlmStepLog.Completed(logger, input.Step, input.CaseId, cost.InputTokens, cost.CacheReadTokens, cost.OutputTokens, cost.Usd, written[0].Id);
        var result = new LlmStepResult(LlmStepStatus.Ok, written[0], written.Skip(1).ToList(), cost.Usd, cost.CacheReadTokens);
        return await idempotency.PutIfAbsentAsync(key, "llm-step", result, time.GetUtcNow(), time.GetUtcNow() + IdempotencyRetention, ct);
    }

    private async Task<BudgetHold> ReserveAsync(LlmStepInput input, LlmStepDefinition definition, string key, int attempt, CancellationToken ct)
    {
        // Hold keys are unique per activity attempt (a released hold is never reused) and include the case ID.
        var reservation = new BudgetReservation(input.Scope.Tenant, input.CaseId, input.Step, $"{key}:t{attempt}",
            Pricing.ReservationUsd(definition.MaxInputTokens(), definition.MaxTokens), definition.Lane, time.GetUtcNow());
        try
        {
            return await budget.ReserveAsync(reservation, ct);
        }
        catch (BudgetExceededException ex)
        {
            throw new ApplicationFailureException("Case budget cap reached", errorType: ex.ErrorType, nonRetryable: true);
        }
        catch (BudgetPausedException ex)
        {
            throw new ApplicationFailureException("Tenant daily budget exhausted", errorType: ex.ErrorType, nonRetryable: true);
        }
    }

    private async Task<StepOutput> ValidateAsync(LlmStepInput input, StepBundle step, Message response, CancellationToken ct)
    {
        string text = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
        JsonElement json;
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            json = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            throw Rejected(input, ["$: not_json"]);
        }
        IReadOnlyList<string> violations = StepOutputValidator.Validate(json, step.Schema, step.Limits);
        if (violations.Count > 0) throw Rejected(input, violations);
        StepOutput produced = await outputs.ProcessAsync(input.Step, json, input.Inputs, ct);
        if (produced.Violations.Count > 0) throw Rejected(input, produced.Violations);
        return produced;
    }

    private ApplicationFailureException Rejected(LlmStepInput input, IReadOnlyList<string> violations)
    {
        Count(input.Step, "schema_invalid");
        LlmStepLog.OutputRejected(logger, input.Step, input.CaseId, violations.Count, string.Join(';', violations.Take(10)));
        return new ApplicationFailureException("Step output failed validation", errorType: ErrorTypes.SchemaInvalid, nonRetryable: true);
    }

    // The full redacted request and response, restricted, 1-year retention (spec Section 7.7); never exported.
    private async Task<ArtifactRef> WriteExchangeAsync(LlmStepInput input, MessageCreateParams request, Message response, UsageCost cost, CancellationToken ct)
    {
        string body = $"{{\"request\":{JsonSerializer.Serialize(request.RawBodyData)},\"response\":{JsonSerializer.Serialize(response)}}}";
        var write = new ArtifactWrite(input.Scope, ArtifactTypes.LlmExchange, new ManifestProducer("llm-step", input.Step, "exchange", Model: AgentCatalog.Model),
            time.GetUtcNow(), input.Inputs, Usage: UsageMath.Manifest(cost));
        return (await artifacts.PutAsync(write, Encoding.UTF8.GetBytes(body), ct)).Ref;
    }

    private static void Count(string step, string status) =>
        AutoDevTelemetry.LlmRequests.Add(1, new(MetricLabels.Step, step), new(MetricLabels.Model, AgentCatalog.Model), new(MetricLabels.Status, status));

    private static void RecordUsage(LlmStepInput input, UsageCost cost)
    {
        void Tokens(string type, long count) => AutoDevTelemetry.LlmTokens.Add(count, new(MetricLabels.Step, input.Step),
            new(MetricLabels.Model, AgentCatalog.Model), new(MetricLabels.Type, type), new(MetricLabels.Tenant, input.Scope.Tenant));
        Tokens("input", cost.InputTokens);
        Tokens("cache_write", cost.CacheWrite5mTokens + cost.CacheWrite1hTokens);
        Tokens("cache_read", cost.CacheReadTokens);
        Tokens("output", cost.OutputTokens);
        AutoDevTelemetry.LlmCostUsd.Add((double)cost.Usd, new(MetricLabels.Step, input.Step), new(MetricLabels.Tenant, input.Scope.Tenant));
        AutoDevTelemetry.LlmCacheReadRatio.Record(UsageMath.CacheReadRatio(cost), new KeyValuePair<string, object?>(MetricLabels.Step, input.Step));
    }
}
