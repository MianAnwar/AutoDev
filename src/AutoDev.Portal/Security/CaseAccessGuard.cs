using System.Security.Claims;
using AutoDev.Contracts.Cases;
using AutoDev.Data.Cases;
using AutoDev.Edge.Security.Temporal;
using AutoDev.Observability;

namespace AutoDev.Portal.Security;

/// <summary>The outcome of <see cref="CaseAccessGuard.CheckAsync"/>.</summary>
/// <param name="Allowed">The user may see the case.</param>
/// <param name="Status">The case status when allowed (live or from the read model); null otherwise.</param>
/// <param name="Live">The status came from the case workflow's <c>GetStatus</c>, not the read model.</param>
public sealed record CaseAccessCheck(bool Allowed, CaseStatus? Status, bool Live);

/// <summary>
/// Loads a case's status (live <c>GetStatus</c>, else the read model) and applies <see cref="CaseAccess"/> for one view.
/// Every refusal is logged as <see cref="LogEvents.Edge.PortalAccessDenied"/> with the view and reason only.
/// </summary>
public sealed partial class CaseAccessGuard(IEdgeWorkflowClient temporal, ICaseReadModel cases, ILogger<CaseAccessGuard> logger)
{
    /// <summary>Checks whether <paramref name="user"/> may see <paramref name="view"/> of <paramref name="caseId"/>.</summary>
    /// <param name="view">A fixed view name for the log: <c>dossier</c>, <c>artifact</c> or <c>timeline</c>.</param>
    public async Task<CaseAccessCheck> CheckAsync(ClaimsPrincipal user, string caseId, string view, CancellationToken cancellationToken = default)
    {
        CaseStatus? status;
        bool live = false;
        try
        {
            status = await temporal.GetStatusAsync(caseId, cancellationToken);
            live = true;
        }
        catch (Exception e) when (e is Temporalio.Exceptions.RpcException or Temporalio.Exceptions.WorkflowQueryFailedException or InvalidOperationException)
        {
            status = await cases.GetAsync(caseId, cancellationToken);
        }
        // TODO(spec §3.1): the CODEOWNERS of the case's scope (GateSpec.CodeownerOids) are in neither GateView nor CaseStatus,
        // so the portal cannot pass them yet; until it can, only SEC sees a security-sensitive case.
        if (CaseAccess.MayView(user, status)) return new CaseAccessCheck(true, status, live);
        Denied(logger, view, status is null ? "unknown_case" : "security_sensitive");
        return new CaseAccessCheck(false, null, live);
    }

    [LoggerMessage(EventId = LogEvents.Edge.PortalAccessDenied, EventName = LogEventNames.PortalAccessDenied, Level = LogLevel.Warning,
        Message = "Portal refused the {View} view of a case: {Reason}")]
    private static partial void Denied(ILogger logger, string view, string reason);
}
