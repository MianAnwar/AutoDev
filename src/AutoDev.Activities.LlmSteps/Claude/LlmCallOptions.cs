using AutoDev.Contracts.Model;

namespace AutoDev.Activities.LlmSteps.Claude;

/// <summary>Per-call settings. The conversation ID is opaque and PHI-free: it is exported on SDK spans in every content mode.</summary>
/// <param name="ConversationId"><c>{caseId}/{phase}/{attempt}/{step-or-agent}</c>.</param>
/// <param name="Timeout">Per-request timeout for non-streaming calls; null keeps the client default.</param>
/// <param name="Lane">Gateway priority lane (spec Section 10.3), sent as <c>x-autodev-lane</c>.</param>
/// <param name="ScriptKey">The step ID or agent name; the scripted client uses it to pick canned responses.</param>
public sealed record LlmCallOptions(string ConversationId, bool Stream, TimeSpan? Timeout, LlmLane Lane, string CaseId, string ScriptKey);
