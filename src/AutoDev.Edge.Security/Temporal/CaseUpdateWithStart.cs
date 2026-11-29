using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using Temporalio.Api.Enums.V1;

namespace AutoDev.Edge.Security.Temporal;

/// <summary>
/// The exact shape of the <c>RegisterMessage</c> update-with-start (spec Sections 3.3, 4.2 and 10.4): workflow type
/// <c>CaseWorkflow</c>, ID <c>case/{caseId}</c>, queue <c>autodev.orchestration</c>, <c>WorkflowIdReusePolicy.RejectDuplicate</c>
/// (a closed case never restarts; a reopen is a new case), <c>IdConflictPolicy.UseExisting</c> and update ID = inbox ID, so
/// a retry attaches to the existing update.
/// </summary>
public sealed record CaseUpdateWithStart(
    string WorkflowType,
    string WorkflowId,
    string TaskQueue,
    WorkflowIdReusePolicy IdReusePolicy,
    WorkflowIdConflictPolicy IdConflictPolicy,
    string UpdateName,
    string UpdateId,
    CaseStart Start,
    InboundMessage Message)
{
    /// <summary>Builds the request for a signed <paramref name="message"/> to the case of <paramref name="start"/>.</summary>
    public static CaseUpdateWithStart RegisterMessage(CaseStart start, InboundMessage message)
    {
        if (message.CaseId != start.CaseId) throw new ArgumentException("The message belongs to another case", nameof(message));
        return new CaseUpdateWithStart(WorkflowTypes.Case, WorkflowIds.Case(start.CaseId), TaskQueues.Orchestration,
            WorkflowIdReusePolicy.RejectDuplicate, WorkflowIdConflictPolicy.UseExisting, WorkflowMessages.Case.RegisterMessage, message.InboxId,
            start, message);
    }
}
