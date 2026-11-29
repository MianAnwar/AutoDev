using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Agents.Telemetry;

/// <summary>Agent harness log events (5000s, Section 7.3 names). Metadata only: no tool input, output or model text.</summary>
internal static partial class AgentLog
{
    [LoggerMessage(EventId = LogEvents.Agents.Started, EventName = LogEventNames.AgentStarted, Level = LogLevel.Information,
        Message = "Agent {Agent} run {AgentRunId} attempt {Attempt} started for case {CaseId} at effort {Effort}")]
    public static partial void Started(ILogger logger, string agent, string agentRunId, int attempt, string caseId, string effort);

    [LoggerMessage(EventId = LogEvents.Agents.ToolAllowed, EventName = LogEventNames.AgentToolAllowed, Level = LogLevel.Debug,
        Message = "Agent {Agent} turn {Turn} tool {Tool} allowed")]
    public static partial void ToolAllowed(ILogger logger, string agent, int turn, string tool);

    [LoggerMessage(EventId = LogEvents.Agents.ToolDenied, EventName = LogEventNames.AgentToolDenied, Level = LogLevel.Warning,
        Message = "Agent {Agent} turn {Turn} tool {Tool} denied: {DenyReason} ({Denials} denials)")]
    public static partial void ToolDenied(ILogger logger, string agent, int turn, string tool, string denyReason, int denials);

    [LoggerMessage(EventId = LogEvents.Agents.Completed, EventName = LogEventNames.AgentCompleted, Level = LogLevel.Information,
        Message = "Agent {Agent} run {AgentRunId} ended {Outcome} after {Turns} turns and {ToolCalls} tool calls, cost {CostUsd}")]
    public static partial void Completed(ILogger logger, string agent, string agentRunId, string outcome, int turns, int toolCalls, decimal costUsd);

    [LoggerMessage(EventId = LogEvents.Agents.BudgetStop, EventName = LogEventNames.AgentBudgetStop, Level = LogLevel.Warning,
        Message = "Agent {Agent} run {AgentRunId} stopped by the {Budget} budget")]
    public static partial void BudgetStop(ILogger logger, string agent, string agentRunId, string budget);

    [LoggerMessage(EventId = LogEvents.Agents.Resumed, EventName = LogEventNames.AgentResumed, Level = LogLevel.Information,
        Message = "Agent {Agent} run {AgentRunId} attempt {Attempt} resumed from turn {Turn}")]
    public static partial void Resumed(ILogger logger, string agent, string agentRunId, int attempt, int turn);

    [LoggerMessage(EventId = LogEvents.Agents.ActivityRetryableFailure, EventName = LogEventNames.AgentActivityRetryableFailure, Level = LogLevel.Warning,
        Message = "Agent {Agent} run {AgentRunId} checkpointed at turn {Turn} and fails retryably with {ErrorType}")]
    public static partial void RetryableFailure(ILogger logger, string agent, string agentRunId, int turn, string errorType);
}
