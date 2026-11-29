namespace AutoDev.Observability;

/// <summary>The <c>event</c> enum of the log schema (spec Section 7.3).</summary>
public static class LogEventNames
{
    // Ingress and case
    public const string IngressAcked = "ingress.acked";
    public const string IngressRejected = "ingress.rejected";
    public const string IdentityResolved = "identity.resolved";
    public const string CaseStarted = "case.started";
    public const string CaseRetryScheduled = "case.retry_scheduled";
    public const string CaseReplan = "case.replan";
    public const string CaseEscalated = "case.escalated";
    public const string CaseParked = "case.parked";
    public const string CasePaused = "case.paused";
    public const string CaseResumed = "case.resumed";
    public const string CaseHandedOff = "case.handed_off";
    public const string CaseClosed = "case.closed";
    public const string PhaseStepsSkipped = "phase.steps_skipped";

    // Intake
    public const string TriageClassified = "triage.classified";
    public const string GuardrailInjectionQuarantined = "guardrail.injection_quarantined";
    public const string JiraLinked = "jira.linked";

    // Privacy
    public const string RedactionCompleted = "redaction.completed";
    public const string RedactionPhiFound = "redaction.phi_found";
    public const string DlpBlocked = "dlp.blocked";
    public const string PhiEgressed = "phi.egressed";
    public const string PrivacyTicketOpened = "privacy.ticket_opened";

    // Gates, leases and budgets
    public const string GateOpened = "gate.opened";
    public const string GateReminder = "gate.reminder";
    public const string GateDecisionAccepted = "gate.decision.accepted";
    public const string GateDecisionRejected = "gate.decision.rejected";
    public const string ClarificationAnswered = "clarification.answered";
    public const string ScopeChangeRequested = "scope_change.requested";
    public const string BudgetExtensionRequested = "budget.extension_requested";
    public const string RepoLeaseQueued = "repo.lease.queued";
    public const string RepoLeaseGranted = "repo.lease.granted";
    public const string RepoLeaseReleased = "repo.lease.released";

    // Agents and LLM
    public const string AgentStarted = "agent.started";
    public const string AgentToolAllowed = "agent.tool.allowed";
    public const string AgentToolDenied = "agent.tool.denied";
    public const string AgentCompleted = "agent.completed";
    public const string AgentBudgetStop = "agent.budget_stop";
    public const string AgentResumed = "agent.resumed";
    public const string AgentActivityRetryableFailure = "agent.activity_retryable_failure";
    public const string LlmRateLimited = "llm.rate_limited";
    public const string LlmSpendLimited = "llm.spend_limited";
    public const string LlmRefused = "llm.refused";

    // Verification, CI and publishing
    public const string VerifyPassed = "verify.passed";
    public const string VerifyFailed = "verify.failed";
    public const string ChangesetRejected = "changeset.rejected";
    public const string GitHubPrOpened = "github.pr.opened";
    public const string CiTriaged = "ci.triaged";
    public const string CiRerunRequested = "ci.rerun_requested";
    public const string WorkflowContinuedAsNew = "workflow.continued_as_new";

    // AutoDev additions: spine, LLM steps, gateway and policy (event IDs in LogEvents)
    public const string CaseNotificationDebt = "case.notification_debt";
    public const string CaseTransition = "case.transition";
    public const string LlmStepCompleted = "llm.step_completed";
    public const string LlmOutputRejected = "llm.output_rejected";
    public const string LlmStepFromStore = "llm.step_from_store";
    public const string LlmGatewayAdmit = "llm_gateway.admit";
    public const string LlmGatewayUpstream = "llm_gateway.upstream";
    public const string PolicyRouting = "policy.routing";
    public const string PolicyRisk = "policy.risk";
    public const string PolicyGateSnapshot = "policy.gate_snapshot";

    // Review fixes (event IDs in LogEvents)
    public const string CaseSnapshotRefused = "case.snapshot_refused";
    public const string CaseStartUnverified = "case.start_unverified";
    public const string CaseOutcomeHeld = "case.outcome_held";
    public const string GateReopened = "gate.reopened";
    public const string IntakeScreenFailedClosed = "intake.screen_failed_closed";
    public const string RedactionInjectionSuspected = "redaction.injection_suspected";
    public const string LlmRenderRefused = "llm.render_refused";
    public const string PolicyComponentRejected = "policy.component_rejected";
    public const string PortalAccessDenied = "portal.access_denied";
    public const string PortalGuestRejected = "portal.guest_rejected";
    public const string SandboxPhiFixtureDenied = "sandbox.phi_fixture_denied";

    // Shared (AutoDev additions for host start-up and hygiene)
    public const string StartupGuardFailed = "startup.guard_failed";
    public const string ConfigurationInvalid = "configuration.invalid";
    public const string SecurityEventDropped = "security.unsigned_message_dropped";
    public const string TelemetrySpanDropped = "telemetry.span_dropped";
}
