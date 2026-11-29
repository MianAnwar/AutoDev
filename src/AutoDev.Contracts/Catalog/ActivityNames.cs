namespace AutoDev.Contracts.Catalog;

/// <summary>
/// Exact activity type names. Interfaces declare <c>[Activity(ActivityNames.X)]</c>; spans are
/// <c>StartActivity:{name}</c> and <c>RunActivity:{name}</c>. A breaking change gets a new name (for example
/// <c>RunImplementerAgentV2</c>, spec Section 4.8).
/// </summary>
public static class ActivityNames
{
    // Chat and notifications (autodev.integrations)
    public const string PostCaseCard = "PostCaseCard";
    public const string UpdateCaseCard = "UpdateCaseCard";
    public const string PostThreadMessage = "PostThreadMessage";
    public const string PostGateCard = "PostGateCard";
    public const string PostReminder = "PostReminder";
    public const string UpdateGateCard = "UpdateGateCard";
    public const string PostPrivateNotice = "PostPrivateNotice";
    public const string PostDirectMessage = "PostDirectMessage";
    public const string PostOpsNotice = "PostOpsNotice";
    public const string RenderProposal = "RenderProposal";

    // Jira (autodev.integrations)
    public const string CreateOrLinkJiraIssue = "CreateOrLinkJiraIssue";
    public const string TransitionJiraIssue = "TransitionJiraIssue";
    public const string AssignJiraIssue = "AssignJiraIssue";
    public const string CommentJiraIssue = "CommentJiraIssue";
    public const string OpenPrivacyTicket = "OpenPrivacyTicket";

    // Inbox, redaction and DLP (autodev.integrations)
    public const string StoreRawMessage = "StoreRawMessage";
    public const string RedactAndScan = "RedactAndScan";
    public const string IngestHumanText = "IngestHumanText";
    public const string ScanOutbound = "ScanOutbound";

    // Artifacts (autodev.integrations)
    public const string WriteManifest = "WriteManifest";
    public const string WriteGateDecision = "WriteGateDecision";
    public const string BuildEscalationPackage = "BuildEscalationPackage";
    public const string MarkSuperseded = "MarkSuperseded";
    public const string RenderProvenance = "RenderProvenance";

    // Routing facts from step artifacts (autodev.integrations)
    public const string ReadArtifactFacts = "ReadArtifactFacts";

    // Ledger (autodev.integrations)
    public const string AppendLedgerEvent = "AppendLedgerEvent";
    public const string RecordGateReassigned = "RecordGateReassigned";
    public const string RecordCaseTransition = "RecordCaseTransition";

    // Repo lease and drift (autodev.integrations)
    public const string RequestRepoLease = "RequestRepoLease";
    public const string ReleaseRepoLease = "ReleaseRepoLease";
    public const string CheckBaseDrift = "CheckBaseDrift";
    public const string CheckRepoLease = "CheckRepoLease";
    public const string SignLeaseGrant = "SignLeaseGrant";
    public const string SignLeaseLost = "SignLeaseLost";

    // Duplicates, overlaps and revisions (autodev.integrations)
    public const string SearchDuplicateCandidates = "SearchDuplicateCandidates";
    public const string FindOverlappingWork = "FindOverlappingWork";
    public const string CollectReviewComments = "CollectReviewComments";
    public const string BuildRevisionRequest = "BuildRevisionRequest";
    public const string BuildCiSummary = "BuildCiSummary";

    // Policy (autodev.integrations)
    public const string EvaluateRoutingPolicy = "EvaluateRoutingPolicy";
    public const string EvaluateRiskPolicy = "EvaluateRiskPolicy";
    public const string SnapshotEligibleApprovers = "SnapshotEligibleApprovers";
    public const string SnapshotGateSpec = "SnapshotGateSpec";

    // Changeset validation (autodev.verify)
    public const string ValidateChangeset = "ValidateChangeset";

    // GitHub (autodev.github-write)
    public const string FetchPrState = "FetchPrState";
    public const string CreateBranchAndCommit = "CreateBranchAndCommit";
    public const string OpenDraftPullRequest = "OpenDraftPullRequest";
    public const string UpdatePullRequest = "UpdatePullRequest";
    public const string RequestReviewers = "RequestReviewers";
    public const string PostPrComment = "PostPrComment";
    public const string AddPrLabels = "AddPrLabels";
    public const string RequestCiRerun = "RequestCiRerun";

    // LLM steps (autodev.llm)
    public const string RunLlmStep = "RunLlmStep";

    // Agents (autodev.agents.explore, autodev.agents.implement)
    public const string RunInvestigatorAgent = "RunInvestigatorAgent";
    public const string RunImpactAnalystAgent = "RunImpactAnalystAgent";
    public const string RunReproducerAgent = "RunReproducerAgent";
    public const string RunImplementerAgent = "RunImplementerAgent";

    // Sandbox (autodev.sandbox) and verification (autodev.verify)
    public const string AcquireSandbox = "AcquireSandbox";
    public const string ReleaseSandbox = "ReleaseSandbox";
    public const string PinRepo = "PinRepo";
    public const string BuildRepoMap = "BuildRepoMap";
    public const string ValidateEvidence = "ValidateEvidence";
    public const string ExtractChangeset = "ExtractChangeset";
    public const string ConfirmRepro = "ConfirmRepro";
    public const string RunVerification = "RunVerification";

    // FinOps (autodev.finops)
    public const string FetchClaudeCostReport = "FetchClaudeCostReport";
    public const string ReconcileCostLedger = "ReconcileCostLedger";
    public const string RotateClaudeApiKey = "RotateClaudeApiKey";

    // Kill switch, keys and budget (autodev.integrations)
    public const string GetControlState = "GetControlState";
    public const string GetTrustedKeys = "GetTrustedKeys";
    public const string GetCaseBudget = "GetCaseBudget";
    public const string AdjustCaseBudget = "AdjustCaseBudget";
    public const string RecordGuardrailEvent = "RecordGuardrailEvent";

    // Operations workflows (autodev.integrations)
    public const string FindCasesNeedingAttention = "FindCasesNeedingAttention";
    public const string SweepOutboundPhi = "SweepOutboundPhi";
    public const string ApplyRetention = "ApplyRetention";
    public const string RunSyntheticProbe = "RunSyntheticProbe";
    public const string CollectOutcomeMetrics = "CollectOutcomeMetrics";
    public const string AnchorLedger = "AnchorLedger";
    public const string VerifyLedgerChain = "VerifyLedgerChain";
}
