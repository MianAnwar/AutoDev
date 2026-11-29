using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.LlmGateway.Proxy;

/// <summary>Gateway logs (4100s inside the LlmSteps range): lane, workspace, decision, status, timings. Never bodies.</summary>
internal static partial class GatewayLog
{
    [LoggerMessage(EventId = LogEvents.LlmSteps.GatewayAdmission, EventName = LogEventNames.LlmGatewayAdmit, Level = LogLevel.Information,
        Message = "Lane {Lane} workspace {Workspace}: {Decision} after {WaitedMs} ms")]
    public static partial void Admission(ILogger logger, string lane, string workspace, string decision, long waitedMs);

    [LoggerMessage(EventId = LogEvents.LlmSteps.GatewayUpstream, EventName = LogEventNames.LlmGatewayUpstream, Level = LogLevel.Information,
        Message = "Lane {Lane} workspace {Workspace}: upstream {Status}, request {RequestId}")]
    public static partial void Upstream(ILogger logger, string lane, string workspace, int status, string? requestId);

    [LoggerMessage(EventId = LogEvents.LlmSteps.GatewaySpendLimited, EventName = LogEventNames.LlmSpendLimited, Level = LogLevel.Error,
        Message = "Workspace {Workspace} hit its spend limit; passed through to the caller")]
    public static partial void SpendLimited(ILogger logger, string workspace);
}
