using System.Text;
using AutoDev.LlmGateway.Auth;
using AutoDev.Observability;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace AutoDev.LlmGateway.Proxy;

/// <summary>
/// YARP transforms (spec Sections 9.1 and 10.3): strip any client credential and AutoDev routing headers, inject the
/// workspace credential, and log upstream responses as metadata only. A 429 body is read only to classify it and is
/// written back unchanged: spend limits pass through to the caller.
/// </summary>
public static class GatewayTransforms
{
    private static readonly string[] StrippedHeaders = ["x-api-key", "authorization", AdmissionMiddleware.LaneHeader, AdmissionMiddleware.CaseHeader];

    /// <summary>Adds the request and response transforms.</summary>
    public static void Apply(TransformBuilderContext builder)
    {
        builder.AddRequestTransform(async context =>
        {
            foreach (string header in StrippedHeaders) context.ProxyRequest.Headers.Remove(header);
            string workspace = (string)context.HttpContext.Items[GatewayItems.Workspace]!;
            var credentials = context.HttpContext.RequestServices.GetRequiredService<ICredentialProvider>();
            if (await credentials.GetAsync(workspace, context.HttpContext.RequestAborted) is { } credential)
                context.ProxyRequest.Headers.TryAddWithoutValidation(credential.Header, credential.Value);
        });

        builder.AddResponseTransform(async context =>
        {
            if (context.ProxyResponse is null) return;
            var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("AutoDev.LlmGateway");
            string workspace = (string)context.HttpContext.Items[GatewayItems.Workspace]!;
            string lane = (string)context.HttpContext.Items[GatewayItems.Lane]!;
            int status = (int)context.ProxyResponse.StatusCode;
            string? requestId = context.ProxyResponse.Headers.TryGetValues("request-id", out var ids) ? ids.FirstOrDefault() : null;
            GatewayLog.Upstream(logger, lane, workspace, status, requestId);
            if (status != StatusCodes.Status429TooManyRequests) return;

            string body = await context.ProxyResponse.Content.ReadAsStringAsync(context.HttpContext.RequestAborted);
            bool spend = UpstreamClassifier.IsSpendLimit(body, context.ProxyResponse.Headers.RetryAfter is not null);
            AutoDevTelemetry.LlmRequests.Add(1, new(MetricLabels.Step, "gateway"), new(MetricLabels.Model, "claude-opus-5-5"),
                new(MetricLabels.Status, spend ? "spend_limit" : "429"));
            if (spend) GatewayLog.SpendLimited(logger, workspace);
            context.SuppressResponseBody = true;
            await context.HttpContext.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(body), context.HttpContext.RequestAborted);
        });
    }
}
