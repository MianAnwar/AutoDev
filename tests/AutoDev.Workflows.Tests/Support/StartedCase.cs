using AutoDev.Contracts.Cases;
using AutoDev.Workflows.Cases;
using Temporalio.Client;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>A case started through update-with-start: its handle, the first ack and message, and the first run ID.</summary>
public sealed record StartedCase(WorkflowHandle<CaseWorkflow> Handle, CaseAck Ack, CaseStart Start, InboundMessage First, string FirstRunId)
{
    public string CaseId => Start.CaseId;
}
