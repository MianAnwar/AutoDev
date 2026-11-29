namespace AutoDev.Contracts;

/// <summary>
/// Update, signal and query names (spec Section 4.2 catalog). Workflow handlers declare these names explicitly, and
/// edge services (dispatcher, portal, kill-switch tooling) use them for name-based calls.
/// </summary>
public static class WorkflowMessages
{
    /// <summary><c>CaseWorkflow</c> messages.</summary>
    public static class Case
    {
        /// <summary>Update. Dispatcher-signed envelope, inbox refs only; update ID = inbox ID.</summary>
        public const string RegisterMessage = "RegisterMessage";
        /// <summary>Update with a <c>VerifiedActor</c> token (operator role).</summary>
        public const string RerunPhase = "RerunPhase";
        /// <summary>Update with a <c>VerifiedActor</c> token.</summary>
        public const string TakeOver = "TakeOver";
        /// <summary>Update with a <c>VerifiedActor</c> token.</summary>
        public const string Cancel = "Cancel";
        /// <summary>Update that applies only a signed BudgetExtension <c>gate.decision</c>.</summary>
        public const string AdjustBudget = "AdjustBudget";
        /// <summary>Update; two distinct signed assertions (APO and SEC) for K2 and above.</summary>
        public const string Resume = "Resume";
        /// <summary>Signal (signed envelope; a hint re-read with <c>FetchPrState</c>).</summary>
        public const string PrEvent = "PrEvent";
        /// <summary>Signal (signed envelope; a hint).</summary>
        public const string CiEvent = "CiEvent";
        /// <summary>Signal from <c>RepoCoordinatorWorkflow</c>, signed by an activity.</summary>
        public const string RepoLeaseGranted = "RepoLeaseGranted";
        /// <summary>Signal from <c>RepoCoordinatorWorkflow</c>, signed by an activity.</summary>
        public const string LeaseLost = "LeaseLost";
        /// <summary>Signal signed by the kill-switch tooling (batch signal for K2/K3).</summary>
        public const string Pause = "Pause";
        /// <summary>Unsigned wake-up hint (breaker closed, budget reset, sweeper); never changes state by itself.</summary>
        public const string Nudge = "Nudge";
        /// <summary>Query.</summary>
        public const string GetStatus = "GetStatus";
    }

    /// <summary><c>HumanGateWorkflow</c> messages.</summary>
    public static class Gate
    {
        /// <summary>Update with validator; update ID <c>{gateId}:{actorOid}:{nonce}</c>.</summary>
        public const string SubmitDecision = "SubmitDecision";
        /// <summary>Update (requester or case owner, <c>VerifiedActor</c> token).</summary>
        public const string Withdraw = "Withdraw";
        /// <summary>Update (EM or case owner, <c>VerifiedActor</c> token): adds named CODEOWNERS and a new nonce.</summary>
        public const string Reassign = "Reassign";
        /// <summary>Signal: clarification inbox ref forwarded by the parent.</summary>
        public const string SubmitAnswer = "SubmitAnswer";
        /// <summary>Query.</summary>
        public const string GetGate = "GetGate";
    }

    /// <summary><c>RepoCoordinatorWorkflow</c> messages.</summary>
    public static class RepoCoordinator
    {
        /// <summary>Signal (signal-with-start from <c>RequestRepoLease</c>).</summary>
        public const string Acquire = "Acquire";
        /// <summary>Signal from <c>ReleaseRepoLease</c>.</summary>
        public const string Release = "Release";
        /// <summary>Signal from the case's renewal coroutine every 30 min.</summary>
        public const string Renew = "Renew";
        /// <summary>Signal when the case's PR closes.</summary>
        public const string DropClaim = "DropClaim";
        /// <summary>Query: leases, queue and soft claims.</summary>
        public const string GetLeases = "GetLeases";
    }
}
