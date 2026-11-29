using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Activities.LlmSteps;

/// <summary>LLM step log events (4000s). Structured metadata only: step, codes, counts, tokens, cost.</summary>
internal static partial class LlmStepLog
{
    [LoggerMessage(EventId = LogEvents.LlmSteps.RateLimited, EventName = LogEventNames.LlmRateLimited, Level = LogLevel.Warning,
        Message = "Step {Step} for case {CaseId} rate limited; retry in {RetryDelaySeconds} s")]
    public static partial void RateLimited(ILogger logger, string step, string caseId, double retryDelaySeconds);

    [LoggerMessage(EventId = LogEvents.LlmSteps.SpendLimited, EventName = LogEventNames.LlmSpendLimited, Level = LogLevel.Error,
        Message = "Step {Step} for case {CaseId} hit the workspace spend limit")]
    public static partial void SpendLimited(ILogger logger, string step, string caseId);

    [LoggerMessage(EventId = LogEvents.LlmSteps.Refused, EventName = LogEventNames.LlmRefused, Level = LogLevel.Warning,
        Message = "Step {Step} for case {CaseId} refused with category {Category}")]
    public static partial void Refused(ILogger logger, string step, string caseId, string? category);

    [LoggerMessage(EventId = LogEvents.LlmSteps.StepCompleted, EventName = LogEventNames.LlmStepCompleted, Level = LogLevel.Information,
        Message = "Step {Step} for case {CaseId} completed: in {InputTokens}, cache read {CacheReadTokens}, out {OutputTokens}, cost {CostUsd}, artifact {ArtifactId}")]
    public static partial void Completed(ILogger logger, string step, string caseId, long inputTokens, long cacheReadTokens, long outputTokens, decimal costUsd, string artifactId);

    [LoggerMessage(EventId = LogEvents.LlmSteps.OutputRejected, EventName = LogEventNames.LlmOutputRejected, Level = LogLevel.Warning,
        Message = "Step {Step} for case {CaseId} output rejected: {ViolationCount} violations at {Paths}")]
    public static partial void OutputRejected(ILogger logger, string step, string caseId, int violationCount, string paths);

    [LoggerMessage(EventId = LogEvents.LlmSteps.RenderRefused, EventName = LogEventNames.LlmRenderRefused, Level = LogLevel.Warning,
        Message = "Artifact {ArtifactId} of type {ArtifactType} refused as model input: {Reason}")]
    public static partial void RenderRefused(ILogger logger, string artifactType, string artifactId, string reason);

    [LoggerMessage(EventId = LogEvents.LlmSteps.StepFromStore, EventName = LogEventNames.LlmStepFromStore, Level = LogLevel.Information,
        Message = "Step {Step} for case {CaseId} returned the stored result; no tokens spent")]
    public static partial void FromStore(ILogger logger, string step, string caseId);
}
