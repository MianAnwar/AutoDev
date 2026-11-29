using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Artifacts;

/// <summary>
/// Every artifact type of spec Section 6.1, with its container, format, default trust label and retention. Types added
/// after phase 1 name their manifest data class (<see cref="DataClasses"/>) in their summary.
/// </summary>
public static class ArtifactTypes
{
    public const string ChatRawEvent = "chat.raw_event";
    public const string IntakeRedacted = "intake.redacted";
    public const string IntakeRedactionReport = "intake.redaction_report";
    /// <summary>Token-to-value map, kept only in <c>restricted</c> (Section 6.4). Named by AutoDev; the spec describes it without a type name.</summary>
    public const string IntakeRedactionMap = "intake.redaction_map";
    public const string IntakeQuarantine = "intake.quarantine";
    public const string IntakeSafetyFlags = "intake.safety_flags";
    /// <summary>
    /// One <see cref="IntakeRedacted"/> input after <c>content-safety-screen</c> (Section 5.2, review finding HYG-4): the
    /// redacted text with every quoted span removed by exact match, or withheld entirely when the screen quarantined the
    /// whole message. Written by the screen's post-processing for every redacted input; triage, the planner and revision
    /// read these, never the unscreened text. Same container, trust and retention as <c>intake.redacted</c>; data class
    /// <c>pii-tokenized</c>, redaction <c>tokenized</c>.
    /// </summary>
    public const string IntakeScreened = "intake.screened";
    public const string IntakeCaseBrief = "intake.case_brief";
    public const string IntakeQuestions = "intake.questions";
    public const string IntakeAnswers = "intake.answers";
    public const string IntakeDuplicateVerdict = "intake.duplicate_verdict";
    /// <summary>
    /// Candidate text for <c>duplicate-judge</c> from <c>SearchDuplicateCandidates</c>, fenced as untrusted and capped at
    /// 2,000 characters each (Section 2.3 row 8). Data class <c>pii-tokenized</c>: the text passed redaction.
    /// </summary>
    public const string IntakeDuplicateCandidates = "intake.duplicate_candidates";
    /// <summary>
    /// The overlap banner of <c>FindOverlappingWork</c> (Section 2.3 row 22a): case IDs, PR numbers, Jira keys and repo
    /// paths built by code. Data class <c>internal</c>.
    /// </summary>
    public const string OverlapReport = "overlap.report";
    public const string PolicyRouting = "policy.routing";
    public const string JiraLink = "jira.link";
    public const string RepoPin = "repo.pin";
    public const string RepoMap = "repo.map";
    public const string InvestigationReport = "investigation.report";
    public const string InvestigationValidation = "investigation.validation";
    public const string ImpactAnalysis = "impact.analysis";
    public const string ReproPatch = "repro.patch";
    public const string ReproResult = "repro.result";
    public const string DiagnosisReport = "diagnosis.report";
    public const string PlanOptions = "plan.options";
    public const string PlanCritique = "plan.critique";
    public const string PlanRisk = "plan.risk";
    public const string ProposalPackage = "proposal.package";
    public const string GateDecision = "gate.decision";
    public const string AgentCheckpoint = "agent.checkpoint";
    public const string AgentTranscript = "agent.transcript";
    /// <summary>
    /// The workspace diff an agent checkpoint references (<c>SandboxRequest.PatchRef</c> on the next attempt, Section 5.4).
    /// Data class <c>internal-code</c>.
    /// </summary>
    public const string AgentWorkspacePatch = "agent.workspace_patch";
    /// <summary>
    /// Hand-off notes for the next attempt (<c>AgentRunResult.HandoffNotesRef</c>; at most 2,000 characters, screened;
    /// Section 5.1). Data class <c>internal</c>.
    /// </summary>
    public const string AgentHandoff = "agent.handoff";
    public const string LlmExchange = "llm.exchange";
    public const string ImplChangeset = "impl.changeset";
    public const string ImplResult = "impl.result";
    public const string VerifyReport = "verify.report";
    /// <summary>TRX, SARIF and log attachments of <c>verify.report</c> (Section 6.1 "+ TRX, SARIF, logs").</summary>
    public const string VerifyAttachment = "verify.attachment";
    public const string ReviewFindings = "review.findings";
    public const string PrNarrative = "pr.narrative";
    public const string DlpResult = "dlp.result";
    public const string PrPublication = "pr.publication";
    public const string CiSummary = "ci.summary";
    public const string CiTriage = "ci.triage";
    public const string RevisionRequest = "revision.request";
    public const string EscalationPackage = "escalation.package";
    public const string LearningRetro = "learning.retro";
    public const string EvalCandidate = "eval.candidate";
    public const string OutcomeMetrics = "outcome.metrics";
    public const string CaseManifest = "case.manifest";
    public const string ErrorDetail = "error.detail";
    /// <summary>The PR provenance block rendered by code (Section 6.5).</summary>
    public const string PrProvenance = "pr.provenance";
    /// <summary>
    /// A tenant's Claude cost report for one UTC day, as fetched by <c>FetchClaudeCostReport</c> (Section 10.10). Stored in a
    /// tenant-level scope (<see cref="ArtifactScope.ForTenant"/>), not in a case. Data class <c>internal</c>.
    /// </summary>
    public const string FinOpsCostReport = "finops.cost_report";

    private static readonly Dictionary<string, ArtifactTypeInfo> Table = Build();

    /// <summary>Every known type.</summary>
    public static IReadOnlyCollection<ArtifactTypeInfo> All => Table.Values;

    /// <summary>Facts for <paramref name="type"/>; throws for an unknown type so nothing is stored in the wrong container.</summary>
    public static ArtifactTypeInfo Info(string type) =>
        Table.TryGetValue(type, out ArtifactTypeInfo? info) ? info : throw new ArgumentException($"Unknown artifact type {type}", nameof(type));

    /// <summary>True for a known type.</summary>
    public static bool IsKnown(string type) => Table.ContainsKey(type);

    private static Dictionary<string, ArtifactTypeInfo> Build()
    {
        const string Json = "application/json";
        const string Diff = "text/x-diff";
        var u = TrustLabel.UntrustedDerived;
        var c = ArtifactContainer.Clean;
        var r = ArtifactContainer.Restricted;
        var year = RetentionClass.CaseArtifact;
        ArtifactTypeInfo[] rows =
        [
            new(ChatRawEvent, r, Json, "json", u, RetentionClass.Raw, RestrictedFolder: "raw"),
            new(IntakeRedacted, c, "text/plain", "txt", u, year),
            new(IntakeRedactionReport, c, Json, "json", u, year),
            new(IntakeRedactionMap, r, Json, "json", u, RetentionClass.Raw, RestrictedFolder: "raw"),
            new(IntakeQuarantine, c, Json, "json", u, year),
            new(IntakeSafetyFlags, c, Json, "json", u, year),
            new(IntakeScreened, c, "text/plain", "txt", u, year),
            new(IntakeCaseBrief, c, Json, "json", u, year),
            new(IntakeQuestions, c, Json, "json", u, year),
            new(IntakeAnswers, c, Json, "json", u, year),
            new(IntakeDuplicateVerdict, c, Json, "json", u, year),
            new(IntakeDuplicateCandidates, c, Json, "json", u, year),
            new(OverlapReport, c, Json, "json", u, year),
            new(PolicyRouting, c, Json, "json", u, RetentionClass.Governance, Worm: true),
            new(JiraLink, c, Json, "json", u, year),
            new(RepoPin, c, Json, "json", u, year),
            new(RepoMap, c, Json, "json", u, year),
            new(InvestigationReport, c, Json, "json", u, year),
            new(InvestigationValidation, c, Json, "json", u, year),
            new(ImpactAnalysis, c, Json, "json", u, year),
            new(ReproPatch, c, Diff, "diff", u, year),
            new(ReproResult, c, Json, "json", u, year),
            new(DiagnosisReport, c, Json, "json", u, year),
            new(PlanOptions, c, Json, "json", u, year),
            new(PlanCritique, c, Json, "json", u, year),
            new(PlanRisk, c, Json, "json", u, RetentionClass.Governance, Worm: true),
            new(ProposalPackage, c, Json, "json", u, year),
            new(GateDecision, c, Json, "json", TrustLabel.HumanVerified, RetentionClass.Governance, Worm: true),
            new(AgentCheckpoint, c, Json, "json", u, year),
            new(AgentTranscript, r, "application/jsonl", "jsonl", u, RetentionClass.Transcript, RestrictedFolder: "transcripts"),
            new(AgentWorkspacePatch, c, Diff, "diff", u, year),
            new(AgentHandoff, c, Json, "json", u, year),
            new(LlmExchange, r, Json, "json", u, RetentionClass.Transcript, RestrictedFolder: "llm-exchange"),
            new(ImplChangeset, c, Diff, "diff", u, year),
            new(ImplResult, c, Json, "json", u, year),
            new(VerifyReport, c, Json, "json", u, year),
            new(VerifyAttachment, c, "application/octet-stream", "bin", u, year),
            new(ReviewFindings, c, Json, "json", u, year),
            new(PrNarrative, c, "text/markdown", "md", u, year),
            new(PrProvenance, c, "text/markdown", "md", u, year),
            new(DlpResult, c, Json, "json", u, year),
            new(PrPublication, c, Json, "json", u, year),
            new(CiSummary, c, Json, "json", u, year),
            new(CiTriage, c, Json, "json", u, year),
            new(RevisionRequest, c, Json, "json", u, year),
            new(EscalationPackage, c, Json, "json", u, year),
            new(LearningRetro, c, Json, "json", u, year),
            new(EvalCandidate, c, Json, "json", u, year),
            new(OutcomeMetrics, c, Json, "json", u, year),
            new(CaseManifest, c, Json, "json", u, year),
            new(ErrorDetail, r, Json, "json", u, RetentionClass.ErrorDetail, RestrictedFolder: "error-detail"),
            // TODO(spec §6.4): the retention table has no row for tenant-level FinOps reports; kept 1 year like case artifacts.
            new(FinOpsCostReport, c, Json, "json", u, year, TenantLevel: true),
        ];
        return rows.ToDictionary(row => row.Type, StringComparer.Ordinal);
    }
}
