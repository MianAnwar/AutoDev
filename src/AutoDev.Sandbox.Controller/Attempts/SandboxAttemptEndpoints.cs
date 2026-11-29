using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Sandbox.Controller.Lifecycle;
using AutoDev.Sandbox.Controller.Logging;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Sandbox.Controller.Repos;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Temporalio.Exceptions;

namespace AutoDev.Sandbox.Controller.Attempts;

/// <summary>
/// The sandbox controller's internal attempt API (spec Section 5.4 Resume; <see cref="SandboxAttemptApi"/>), served by the
/// Hosts.Workers sandbox role. <c>POST /internal/sandboxes/reacquire</c> takes a <see cref="SandboxReacquireRequest"/> as
/// JSON (<see cref="JsonSerializerDefaults.Web"/>, the <c>System.Net.Http.Json</c> defaults) and answers:
/// <list type="bullet">
/// <item>200 with a <see cref="SandboxReacquireResponse"/>: the lease bound to the new attempt;</item>
/// <item>409 <c>{"code": "run_mismatch" | "stale_attempt"}</c>: refused;</item>
/// <item>403: the caller is not the agent-runner (<see cref="AttemptApiAuthorizer"/>);</item>
/// <item>400 or 413 <c>{"errorType": "BadRequest", "nonRetryable": true}</c>: malformed or too large;</item>
/// <item>422 or 503 <c>{"errorType", "nonRetryable"}</c>: preparing the sandbox failed with that error type
/// (for example <c>PatchConflict</c>, or the retryable <c>RestoreFailed</c>).</item>
/// </list>
/// The host must also require client certificates on this listener in Production.
/// </summary>
public static class SandboxAttemptEndpoints
{
    /// <summary>The largest accepted request body.</summary>
    public const int MaxRequestBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>Maps the attempt API; fails start-up in Production without the agent-runner identities and CA.</summary>
    public static IEndpointConventionBuilder MapAutoDevSandboxAttemptApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.ServiceProvider.GetRequiredService<AttemptApiAuthorizer>().EnsureConfigured();
        return endpoints.MapPost(SandboxAttemptApi.ReacquirePath, ReacquireAsync);
    }

    private static async Task ReacquireAsync(HttpContext context)
    {
        IServiceProvider services = context.RequestServices;
        ILogger logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SandboxAttemptEndpoints).FullName!);
        CancellationToken cancellationToken = context.RequestAborted;
        if (!await services.GetRequiredService<AttemptApiAuthorizer>().IsAgentRunnerAsync(context, cancellationToken))
        {
            ControllerLog.AttemptApiDenied(logger);
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = MaxRequestBytes;
        SandboxReacquireRequest? request;
        try
        {
            request = await JsonSerializer.DeserializeAsync<SandboxReacquireRequest>(context.Request.Body, Json, cancellationToken);
        }
        catch (Exception e) when (e is JsonException or BadHttpRequestException)
        {
            int status = e is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status400BadRequest;
            await WriteAsync(context, status, new { errorType = ErrorTypes.BadRequest, nonRetryable = true }, cancellationToken);
            return;
        }
        if (request is null || !IsWellFormed(request))
        {
            await WriteAsync(context, StatusCodes.Status400BadRequest, new { errorType = ErrorTypes.BadRequest, nonRetryable = true }, cancellationToken);
            return;
        }

        SandboxReacquireOutcome outcome;
        try
        {
            outcome = await services.GetRequiredService<SandboxLifecycle>().ReacquireAsync(request, cancellationToken);
        }
        catch (ApplicationFailureException e)
        {
            int status = e.NonRetryable ? StatusCodes.Status422UnprocessableEntity : StatusCodes.Status503ServiceUnavailable;
            await WriteAsync(context, status, new { errorType = e.ErrorType ?? "", nonRetryable = e.NonRetryable }, cancellationToken);
            return;
        }

        if (outcome.Lease is not { } lease)
        {
            ControllerLog.ReacquireRefused(logger, request.NewAttempt, outcome.Refusal!);
            await WriteAsync(context, StatusCodes.Status409Conflict, new { code = outcome.Refusal }, cancellationToken);
            return;
        }
        ControllerLog.Reacquired(logger, lease.SandboxId, lease.Attempt);
        await WriteAsync(context, StatusCodes.Status200OK, new SandboxReacquireResponse(lease), cancellationToken);
    }

    /// <summary>
    /// The identifiers that become pod labels are label-safe, the case ID is well formed, the mode is defined, the pin
    /// names a valid repository at a full commit SHA, and the writable scope holds no null. The serializer enforces the
    /// constructor parameters' nullability, but not an init-only list read from a stream, nor its elements.
    /// </summary>
    public static bool IsWellFormed(SandboxReacquireRequest request) =>
        SandboxLabels.IsValue(request.AgentRunId) && SandboxLabels.IsValue(request.Scope.Tenant) && Identifiers.IsCaseId(request.Scope.CaseId)
        && request.NewAttempt >= 1 && Enum.IsDefined(request.PreviousLease.Mode)
        && BundleCache.IsValidRepo(request.Pin.Repo) && BundleCache.IsSha(request.Pin.BaseSha)
        && request.WritableScope is { } scope && scope.All(glob => glob is not null);

    private static async Task WriteAsync<T>(HttpContext context, int status, T body, CancellationToken cancellationToken)
    {
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(body, Json, cancellationToken);
    }
}
