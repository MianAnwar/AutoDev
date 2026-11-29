using AutoDev.Edge.Security;
using AutoDev.Portal.Security;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;

namespace AutoDev.Portal.Actions;

/// <summary>Portal logs: action and result code only.</summary>
internal static partial class PortalLog
{
    [LoggerMessage(EventId = EdgeLogEvents.PortalActionAccepted, EventName = "portal.action", Level = LogLevel.Information,
        Message = "Portal action {Action}: {Result}")]
    public static partial void Action(ILogger logger, string action, string result);

    [LoggerMessage(EventId = EdgeLogEvents.PortalPurgeFailed, EventName = "portal.purge_failed", Level = LogLevel.Warning,
        Message = "Purging expired resume assertions failed ({ErrorCode})")]
    public static partial void PurgeFailed(ILogger logger, string errorCode);
}

/// <summary>
/// Form POST endpoints for the state-changing actions. Forms bind with <c>[FromForm]</c>, so the antiforgery middleware
/// validates every post; results redirect back to the page with a code (post/redirect/get).
/// </summary>
public static class PortalEndpoints
{
    /// <summary>Maps the endpoints under <c>/portal</c>.</summary>
    public static IEndpointRouteBuilder MapPortalActions(this IEndpointRouteBuilder endpoints)
    {
        RouteGroupBuilder group = endpoints.MapGroup("/portal").RequireAuthorization();
        group.MapPost("/gates/decide", async ([FromForm] DecisionForm form, HttpContext http, PortalCommands commands, ILogger<PortalCommands> log,
                CancellationToken ct) =>
        {
            DecisionOutcome outcome = await commands.DecideAsync(http, form, ct);
            return Respond(http, log, "decide", outcome.Code, GateRoutes.Page(form.CaseId, form.GateNumber), outcome.StepUpAuthContext);
        });
        group.MapPost("/cases/rerun", async ([FromForm] RerunForm form, HttpContext http, PortalCommands commands, ILogger<PortalCommands> log,
                CancellationToken ct) =>
            Respond(http, log, "rerun", await commands.RerunAsync(http, form, ct), "/parking"))
            .RequireAuthorization(PortalClaims.OperatorsPolicy);
        group.MapPost("/killswitch/engage", async ([FromForm] EngageForm form, HttpContext http, PortalCommands commands, ILogger<PortalCommands> log,
                CancellationToken ct) =>
            Respond(http, log, "engage", await commands.EngageAsync(http, form, ct), "/killswitch"))
            .RequireAuthorization(PortalClaims.OperatorsPolicy);
        group.MapPost("/killswitch/resume", async ([FromForm] ResumeForm form, HttpContext http, PortalCommands commands, ILogger<PortalCommands> log,
                CancellationToken ct) =>
            Respond(http, log, "resume", await commands.ResumeAsync(http, form, ct), "/killswitch"))
            .RequireAuthorization(PortalClaims.OperatorsPolicy);
        return endpoints;
    }

    private static IResult Respond(HttpContext http, ILogger log, string action, string result, string page, string? stepUpAuthContext = null)
    {
        PortalLog.Action(log, action, result);
        bool production = EdgeMode.IsProduction(http.RequestServices.GetRequiredService<IConfiguration>());
        if (result == PortalCommands.StepUpRequired && production)
        {
            // The challenge names the gate's required authentication context (see PortalSignIn.OnRedirectToIdentityProvider).
            return Results.Challenge(PortalSignIn.StepUpChallenge(page, stepUpAuthContext), [OpenIdConnectDefaults.AuthenticationScheme]);
        }
        return Results.LocalRedirect($"{page}?result={Uri.EscapeDataString(result)}");
    }
}
