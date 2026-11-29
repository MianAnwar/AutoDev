namespace AutoDev.Observability;

/// <summary>
/// Log event IDs for <c>[LoggerMessage(EventId = ..., EventName = LogEventNames....)]</c>. Each group owns a range so IDs
/// never collide; every Section 7.3 event has a fixed ID in the range of the group that emits it. Groups add their own
/// IDs inside their range (above the ones listed here).
/// </summary>
public static class LogEvents
{
    /// <summary>The ranges, by group.</summary>
    public static IReadOnlyList<LogEventRange> Ranges { get; } =
    [
        new("Shared", 1, 999),
        new("Workflows", 1000, 1999),
        new("Integrations", 2000, 2999),
        new("GitHub", 3000, 3999),
        new("LlmSteps", 4000, 4999),
        new("Agents", 5000, 5999),
        new("Policy", 6000, 6999),
        new("Edge", 7000, 7999),
        new("Sandbox", 8000, 8999),
        new("FinOps", 9000, 9499),
        new("Hosts", 9500, 9999),
    ];

    /// <summary>Below 1000: host start-up and telemetry hygiene.</summary>
    public static class Shared
    {
        public const int StartupGuardFailed = 1;
        public const int ConfigurationInvalid = 2;
        /// <summary>An unsigned or badly signed state-changing message was dropped (a security event).</summary>
        public const int SecurityEventDropped = 3;
        public const int TelemetrySpanDropped = 4;
    }

    /// <summary>1000 to 1999: G1 spine (logged through <c>Workflow.Logger</c>).</summary>
    public static class Workflows
    {
        public const int CaseStarted = 1000;
        public const int CaseRetryScheduled = 1001;
        public const int CaseReplan = 1002;
        public const int CaseEscalated = 1003;
        public const int CaseParked = 1004;
        public const int CasePaused = 1005;
        public const int CaseResumed = 1006;
        public const int CaseHandedOff = 1007;
        public const int CaseClosed = 1008;
        public const int PhaseStepsSkipped = 1009;
        public const int GateOpened = 1010;
        public const int GateReminder = 1011;
        public const int GateDecisionAccepted = 1012;
        public const int GateDecisionRejected = 1013;
        public const int ClarificationAnswered = 1014;
        public const int ScopeChangeRequested = 1015;
        public const int BudgetExtensionRequested = 1016;
        public const int RepoLeaseQueued = 1017;
        public const int RepoLeaseGranted = 1018;
        public const int RepoLeaseReleased = 1019;
        public const int WorkflowContinuedAsNew = 1020;
        /// <summary>A notification write exhausted its retries; the case set <c>NotificationDebt</c> (Section 4.3).</summary>
        public const int NotificationDebt = 1021;
        /// <summary>A case state transition (the <c>case.transition</c> ledger action and outbox fact).</summary>
        public const int CaseTransition = 1022;
        /// <summary>A fresh run carried a <c>CaseStart.Snapshot</c>; it was ignored (a security event, finding SEC-1).</summary>
        public const int SnapshotStartRefused = 1023;
        /// <summary>No verified start <c>RegisterMessage</c> arrived in time; the case is rejected (finding SEC-1).</summary>
        public const int StartUnverified = 1024;
        /// <summary>A phase or activity result landed while Paused; it was held and the phase re-runs on Resume (finding WF-1).</summary>
        public const int OutcomeHeldWhilePaused = 1025;
        /// <summary>Re-run or Resume from Parked reopened a gate with a new nonce (finding WF-5).</summary>
        public const int GateReopened = 1026;
        /// <summary>The content-safety screen was refused, failed or flagged; intake failed closed (finding HYG-3).</summary>
        public const int ScreenFailedClosed = 1027;
    }

    /// <summary>2000 to 2999: G2 chat, Jira, redaction, DLP, artifacts, ledger.</summary>
    public static class Integrations
    {
        public const int JiraLinked = 2000;
        public const int RedactionCompleted = 2001;
        public const int RedactionPhiFound = 2002;
        public const int DlpBlocked = 2003;
        public const int PhiEgressed = 2004;
        public const int PrivacyTicketOpened = 2005;
        /// <summary>The deterministic injection heuristics matched during redaction (finding HYG-3).</summary>
        public const int InjectionSuspected = 2012;
    }

    /// <summary>3000 to 3999: G2 GitHub writer.</summary>
    public static class GitHub
    {
        public const int PrOpened = 3000;
        public const int CiRerunRequested = 3001;
    }

    /// <summary>4000 to 4999: G3 LLM steps.</summary>
    public static class LlmSteps
    {
        public const int TriageClassified = 4000;
        public const int InjectionQuarantined = 4001;
        public const int RateLimited = 4002;
        public const int SpendLimited = 4003;
        public const int Refused = 4004;
        public const int CiTriaged = 4005;
        /// <summary>A step completed: tokens, cost and the output artifact ID.</summary>
        public const int StepCompleted = 4010;
        /// <summary>A step's output failed validation (JSON paths and counts only).</summary>
        public const int OutputRejected = 4011;
        /// <summary>A step returned its stored result by idempotency key; no tokens spent.</summary>
        public const int StepFromStore = 4012;
        /// <summary>The renderer refused a <c>restricted</c> or <c>phi</c> artifact as model input (finding HYG-3).</summary>
        public const int RenderRefused = 4013;
        /// <summary>LLM gateway (4100s): a lane admission decision.</summary>
        public const int GatewayAdmission = 4100;
        /// <summary>LLM gateway: the upstream status of a forwarded call.</summary>
        public const int GatewayUpstream = 4101;
        /// <summary>LLM gateway: a workspace spend limit passed through to the caller.</summary>
        public const int GatewaySpendLimited = 4102;
    }

    /// <summary>5000 to 5999: G3 agent harness.</summary>
    public static class Agents
    {
        public const int Started = 5000;
        public const int ToolAllowed = 5001;
        public const int ToolDenied = 5002;
        public const int Completed = 5003;
        public const int BudgetStop = 5004;
        public const int Resumed = 5005;
        public const int ActivityRetryableFailure = 5006;
    }

    /// <summary>6000 to 6999: G3 policy evaluation and changeset validation.</summary>
    public static class Policy
    {
        public const int ChangesetRejected = 6000;
        /// <summary>A routing decision (<c>EvaluateRoutingPolicy</c>).</summary>
        public const int Routing = 6001;
        /// <summary>A risk decision (<c>EvaluateRiskPolicy</c>).</summary>
        public const int Risk = 6002;
        /// <summary>A gate snapshot (<c>SnapshotGateSpec</c>).</summary>
        public const int GateSnapshot = 6003;
        /// <summary>A model-derived component is not in the service catalog (finding HYG-5).</summary>
        public const int ComponentRejected = 6004;
    }

    /// <summary>7000 to 7999: G4 ingress, dispatcher, approval signer, Governor, portal.</summary>
    public static class Edge
    {
        public const int IngressAcked = 7000;
        public const int IngressRejected = 7001;
        public const int IdentityResolved = 7002;
        /// <summary>The portal refused a security-sensitive case view (finding SEC-6).</summary>
        public const int PortalAccessDenied = 7003;
        /// <summary>The portal refused a guest or external account at sign-in (finding SEC-6).</summary>
        public const int GuestSignInRejected = 7004;
    }

    /// <summary>8000 to 8999: G5 sandbox controller, daemon and verify runner.</summary>
    public static class Sandbox
    {
        public const int VerifyPassed = 8000;
        public const int VerifyFailed = 8001;
        /// <summary>sandboxd refused a read of, or skipped, a file on the PHI-fixture deny-list (finding HYG-1).</summary>
        public const int PhiFixtureDenied = 8002;
    }

    /// <summary>9000 to 9499: G2 FinOps.</summary>
    public static class FinOps
    {
        public const int CostReconciled = 9000;
    }

    /// <summary>9500 to 9999: host wiring (integration phase).</summary>
    public static class Hosts
    {
        public const int WorkerStarted = 9500;
    }

    /// <summary>The range that contains <paramref name="eventId"/>.</summary>
    public static LogEventRange RangeOf(int eventId) =>
        Ranges.FirstOrDefault(r => r.Contains(eventId)) ?? throw new ArgumentOutOfRangeException(nameof(eventId));
}
