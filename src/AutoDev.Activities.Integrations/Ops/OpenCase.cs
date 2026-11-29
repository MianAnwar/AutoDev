using AutoDev.Contracts.Model;

namespace AutoDev.Activities.Integrations.Ops;

/// <summary>A running <c>CaseWorkflow</c> as seen through its search attributes (metadata only, spec Section 4.2).</summary>
public sealed record OpenCase(string WorkflowId, string CaseId, CaseStateName State, DateTimeOffset StateEnteredAt, bool NotificationDebt);
