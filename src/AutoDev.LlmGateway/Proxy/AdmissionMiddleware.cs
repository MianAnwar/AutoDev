using System.Diagnostics;
using System.Globalization;
using AutoDev.Contracts.Model;
using AutoDev.LlmGateway.Lanes;
using AutoDev.Observability;
using Microsoft.Extensions.Options;

namespace AutoDev.LlmGateway.Proxy;

/// <summary>
/// Runs before the proxy (spec Sections 8.7 and 10.3): K3 denies every call; otherwise the request is admitted to its
/// lane's bucket or rejected with 429 and a <c>retry-after</c> (so workers classify it as a rate limit, never a
/// spend limit). Uses the <c>x-autodev-lane</c> and <c>x-autodev-case-id</c> headers and the body length only.
/// </summary>
// TODO(spec §10.10): deny P2 and P3 here at 100% of the tenant daily budget; today IBudgetLedger enforces it at reservation in the workers.
public sealed class AdmissionMiddleware(RequestDelegate next, LaneAdmission admission, IOptionsMonitor<GatewayOptions> options, ILogger<AdmissionMiddleware> logger)
{
    public const string LaneHeader = "x-autodev-lane";
    public const string CaseHeader = "x-autodev-case-id";

    /// <summary>Admits or rejects the request.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        GatewayOptions o = options.CurrentValue;
        if (o.DenyAll)
        {
            await RejectAsync(context, StatusCodes.Status403Forbidden, "permission_error", "AutoDev kill switch K3 is engaged", null);
            return;
        }
        LlmLane lane = LaneRules.Parse(context.Request.Headers[LaneHeader]);
        string workspace = o.LaneWorkspaces[lane];
        string? caseId = context.Request.Headers[CaseHeader].FirstOrDefault();
        long estimated = 64 + ((context.Request.ContentLength ?? 0) + 2) / 3;

        using Activity? span = AutoDevTelemetry.Source.StartActivity(SpanNames.LlmGatewayAdmit);
        span?.SetTag(TelemetryAttributes.Lane, lane.ToString());
        AdmissionDecision decision = await admission.AdmitAsync(lane, workspace, "claude-opus-5-5", caseId, estimated,
            o.InputTokensPerMinute.GetValueOrDefault(workspace, 100_000), context.RequestAborted);
        span?.SetTag(TelemetryAttributes.Decision, decision.Reason);
        AutoDevTelemetry.LlmGatewayWait.Record(decision.Waited.TotalMilliseconds, new KeyValuePair<string, object?>(MetricLabels.Lane, lane.ToString()));
        GatewayLog.Admission(logger, lane.ToString(), workspace, decision.Reason, (long)decision.Waited.TotalMilliseconds);
        if (!decision.Admitted)
        {
            await RejectAsync(context, StatusCodes.Status429TooManyRequests, "rate_limit_error", "AutoDev gateway lane budget exhausted", decision.RetryAfter);
            return;
        }
        context.Items[GatewayItems.Workspace] = workspace;
        context.Items[GatewayItems.Lane] = lane.ToString();
        await next(context);
    }

    private static async Task RejectAsync(HttpContext context, int status, string type, string message, TimeSpan? retryAfter)
    {
        context.Response.StatusCode = status;
        if (retryAfter is { } wait)
            context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        await context.Response.WriteAsJsonAsync(new { type = "error", error = new { type, message } }, context.RequestAborted);
    }
}
