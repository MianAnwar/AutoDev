using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Evaluation;

/// <summary>What a gate's approval rule depends on (spec Sections 4.6 and 8.4).</summary>
public sealed record GateFacts(GateKind Kind, CaseKind? CaseKind, RiskDecision? Risk, bool SecuritySensitive, BudgetRequestInfo? Budget);
