using System.Diagnostics;
using System.Text.Json;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Observability;
using AutoDev.Policy.Changesets;
using AutoDev.Policy.Directory;
using AutoDev.Policy.Evaluation;
using AutoDev.Policy.Rules;
using Microsoft.Extensions.Logging;
using Temporalio.Activities;

namespace AutoDev.Policy.Activities;

/// <summary>
/// <see cref="IPolicyActivities"/> on <c>autodev.integrations</c> (spec Sections 2.3 rows 9 and 21, 4.6, 8.3 and 8.4).
/// Each method reads its input artifacts, calls a pure <see cref="PolicyEvaluator"/> function, writes the decision
/// with its reason trace as a WORM artifact and stamps the policy version and a deterministic decision ID.
/// </summary>
public sealed class PolicyActivities(
    IPolicySource policySource,
    IArtifactStore artifacts,
    ICodeOwnersSource codeOwners,
    IRoleDirectory directory,
    ITrustedKeyProvider trustedKeys,
    TimeProvider time,
    ILogger<PolicyActivities> logger) : IPolicyActivities
{
    private static readonly ManifestProducer Producer = new("policy", "policy-evaluator", "1");

    /// <inheritdoc />
    public async Task<RoutingDecision> EvaluateRoutingPolicyAsync(RoutingPolicyRequest request)
    {
        CancellationToken ct = CancellationTokenOf();
        var evaluator = new PolicyEvaluator(policySource.Current);
        using Activity? span = StartSpan(evaluator.Version, "routing");

        JsonElement brief = await ArtifactJsonReader.ReadAsync(artifacts, request.BriefRef, ct);
        bool injection = false;
        if (request.SafetyFlagsRef is { } flagsRef)
        {
            JsonElement flags = await ArtifactJsonReader.ReadAsync(artifacts, flagsRef, ct);
            injection = flags.Bool("injection") || flags.Bool("socialEngineering");
        }
        var input = new RouteInput(
            request.Scope.Tenant,
            brief.String("repo"),
            brief.String("component"),
            brief.Strings("lob"),
            Enum.TryParse(brief.String("kind"), ignoreCase: true, out CaseKind kind) ? kind : CaseKind.Other,
            brief.Bool("securitySensitive"),
            brief.String("summary"),
            injection,
            request.Synthetic);
        PolicyResult<RouteOutcome> result = evaluator.Route(input, time.GetUtcNow());
        RouteOutcome route = result.Value;
        if (result.Trace.Any(step => step.Rule == PolicyEvaluator.ComponentRejectedRule)) PolicyLog.ComponentRejected(logger, request.Scope.CaseId, evaluator.Version);
        string decisionId = PolicyDecisionIds.For(evaluator.Version, "routing", request.BriefRef.Sha256, request.SafetyFlagsRef?.Sha256, request.Synthetic.ToString());

        ArtifactRef stored = await WriteAsync(request.Scope, ArtifactTypes.PolicyRouting,
            new { decisionId, policyVersion = evaluator.Version, outcome = Describe(route), trace = result.Trace },
            [request.BriefRef, .. Optional(request.SafetyFlagsRef)], ct);
        span?.SetTag(TelemetryAttributes.PolicyDecision, route.InScope ? "in_scope" : route.OutOfScopeReason);
        PolicyLog.Routed(logger, request.Scope.CaseId, route.InScope, route.OutOfScopeReason, route.Autonomy.ToString(), evaluator.Version);

        RepoRule? repo = route.Repo;
        return new RoutingDecision
        {
            Ref = stored,
            InScope = route.InScope,
            Autonomy = route.Autonomy,
            PolicyVersion = evaluator.Version,
            PolicyDecisionId = decisionId,
            OutOfScopeReason = route.OutOfScopeReason,
            OwningTeamPointer = route.OwningTeamPointer,
            Repo = repo is null ? null : RepoId.Parse(repo.Repo),
            BaseBranch = repo?.BaseBranch,
            Component = route.Component,
            Lobs = route.Lobs,
            Team = repo?.Team,
            CaseOwnerOid = repo?.CaseOwnerOid,
            TriageOwnerOid = repo?.TriageOwnerOid,
            JiraProject = repo?.JiraProject,
            SecuritySensitive = route.SecuritySensitive,
            AppSecChannel = route.AppSecChannel,
            ShadowChannel = route.ShadowChannel,
            ForkOwner = route.ForkOwner,
        };
    }

    /// <inheritdoc />
    public async Task<RiskDecision> EvaluateRiskPolicyAsync(RiskPolicyRequest request)
    {
        CancellationToken ct = CancellationTokenOf();
        var evaluator = new PolicyEvaluator(policySource.Current);
        using Activity? span = StartSpan(evaluator.Version, "risk");
        string repo = request.Pin.Repo.FullName();

        RiskInput input = request.Subject == RiskSubject.Plan
            ? await PlanInputAsync(request, repo, ct)
            : await ChangesetInputAsync(request, repo, evaluator, ct);
        PolicyResult<RiskOutcome> result = evaluator.Risk(input);
        RiskOutcome risk = result.Value;
        string decisionId = PolicyDecisionIds.For(evaluator.Version, "risk", request.TargetRef.Sha256, request.OptionId,
            request.InjectionFlagged.ToString(), request.ApprovedTier?.ToString(), string.Join(',', request.ApprovedScope ?? []),
            request.ApprovedOptionRef?.Sha256);

        ArtifactRef stored = await WriteAsync(request.Scope, ArtifactTypes.PlanRisk,
            new { decisionId, policyVersion = evaluator.Version, subject = request.Subject, optionId = request.OptionId, tier = risk.Tier,
                  changeClass = risk.Class, risk.ProtectedPathHits, risk.OutOfScopePaths, risk.ExceedsApprovedTier, risk.ExceedsLineCap,
                  risk.UnlistedContractChange, trace = result.Trace },
            [request.TargetRef, .. Optional(request.ApprovedOptionRef)], ct);

        var decision = new RiskDecision
        {
            Ref = stored,
            Tier = risk.Tier,
            Class = risk.Class,
            Quorum = risk.Approvals.Quorum,
            RequiredRoles = risk.Approvals.RequiredRoles(),
            RoleSlots = risk.Approvals.RoleSlots,
            RequiresStepUp = risk.Approvals.StepUp,
            PortalOnly = risk.Approvals.PortalOnly,
            CaseCapUsd = risk.CaseCapUsd,
            DiffLineCap = risk.DiffLineCap,
            DiffLines = input.Subject == RiskSubject.Changeset ? input.Lines : 0,
            OutOfScopePaths = risk.OutOfScopePaths,
            ProtectedPathHits = risk.ProtectedPathHits,
            UnlistedContractChange = risk.UnlistedContractChange,
            ExceedsApprovedTier = risk.ExceedsApprovedTier,
            ExceedsLineCap = risk.ExceedsLineCap,
            ApprovalValidity = risk.Approvals.ApprovalValidity,
            PolicyVersion = evaluator.Version,
            PolicyDecisionId = decisionId,
        };
        span?.SetTag(TelemetryAttributes.PolicyDecision, risk.Tier.ToString());
        PolicyLog.RiskDecided(logger, request.Scope.CaseId, request.Subject.ToString(), risk.Tier.ToString(), decision.IsScopeViolation(), evaluator.Version);
        return decision;
    }

    /// <inheritdoc />
    public async Task<ApproverSnapshot> SnapshotEligibleApproversAsync(ApproverSnapshotRequest request)
    {
        CancellationToken ct = CancellationTokenOf();
        var evaluator = new PolicyEvaluator(policySource.Current);
        IReadOnlySet<string> owners = await ScopeOwnersAsync(request.Repo, request.ScopePaths, ct);
        IReadOnlyDictionary<string, IReadOnlyList<ActorRole>> teamRoles = await directory.GetTeamRolesAsync(request.Team, ct);
        Dictionary<string, IReadOnlyList<ActorRole>> eligible = await PlanApproversAsync(evaluator, owners, teamRoles, request.Team, ct);
        string? em = teamRoles.FirstOrDefault(t => t.Value.Contains(ActorRole.EngineeringManager)).Key;
        AddContextualRole(eligible, request.CaseOwnerOid, ActorRole.CaseOwner);
        return new ApproverSnapshot(eligible.ToDictionary(e => e.Key, e => e.Value), em, evaluator.Version);
    }

    /// <inheritdoc />
    public async Task<GateSpec> SnapshotGateSpecAsync(GateSpecRequest request)
    {
        CancellationToken ct = CancellationTokenOf();
        var evaluator = new PolicyEvaluator(policySource.Current);
        using Activity? span = StartSpan(evaluator.Version, "gate");
        RepoRule? repo = evaluator.Bundle.FindRepo(request.Repo?.FullName());
        string? team = repo?.Team;

        var facts = new GateFacts(request.Kind, request.CaseKind, request.Risk, request.SecuritySensitive, request.Budget);
        ApprovalRequirement requirement = evaluator.GateRequirement(facts).Value;

        // Snapshotted for Reassign and the budget gate (findings SEC-4, SEC-5): every CODEOWNER of the scope and the team's EMs.
        IReadOnlySet<string> owners = request.Repo is not null && request.ScopePaths.Count > 0
            ? await ScopeOwnersAsync(request.Repo, request.ScopePaths, ct)
            : new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyDictionary<string, IReadOnlyList<ActorRole>> teamRoles = team is not null
            ? await directory.GetTeamRolesAsync(team, ct)
            : new Dictionary<string, IReadOnlyList<ActorRole>>(StringComparer.Ordinal);
        List<string> managers = [.. teamRoles.Where(t => t.Value.Contains(ActorRole.EngineeringManager)).Select(t => t.Key).Order(StringComparer.Ordinal)];

        var eligible = new Dictionary<string, IReadOnlyList<ActorRole>>(StringComparer.Ordinal);
        if (request.Kind is GateKind.PlanApproval or GateKind.ScopeChange && request.Repo is not null && team is not null)
        {
            eligible = await PlanApproversAsync(evaluator, owners, teamRoles, team, ct);
        }
        else
        {
            foreach (string oid in managers) eligible[oid] = [ActorRole.EngineeringManager];
        }
        AddContextualRole(eligible, request.CaseOwnerOid, ActorRole.CaseOwner);
        AddContextualRole(eligible, request.RequesterOid, ActorRole.Requester);
        if (requirement.ExcludeRequester) eligible.Remove(request.RequesterOid);
        var required = requirement.RequiredRoles();
        eligible = eligible.Where(e => e.Value.Any(required.Contains)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

        BusinessCalendar calendar = evaluator.CalendarFor(team);
        (IReadOnlyList<ReminderRung> ladder, TimeSpan expiry) = GateLadder.Build(calendar, request.OpenedAt, requirement.Ladder, requirement.ExpiryBusinessDays);

        var spec = new GateSpec
        {
            GateId = request.GateId,
            CaseId = request.CaseId,
            Tenant = request.Tenant,
            Kind = request.Kind,
            PlanVersion = request.PlanVersion,
            PlanSha256 = request.PlanSha256 ?? "",
            BaseSha = request.BaseSha ?? "",
            Nonce = request.Nonce,
            Tier = request.Risk?.Tier,
            Quorum = requirement.Quorum,
            RequiredRoles = required,
            RoleSlots = requirement.RoleSlots,
            Eligible = eligible,
            AllowedDecisions = request.AllowedDecisions,
            ExcludeRequester = requirement.ExcludeRequester,
            RequesterOid = request.RequesterOid,
            CaseOwnerOid = request.CaseOwnerOid,
            RequiresStepUp = requirement.StepUp,
            RequiredAuthContext = requirement.StepUp ? evaluator.Bundle.Approvals.StepUpAuthContext : null,
            CodeownerOids = [.. owners.Order(StringComparer.Ordinal)],
            EngineeringManagerOids = managers,
            PortalOnly = requirement.PortalOnly,
            Ladder = ladder,
            TrustedKeys = await trustedKeys.GetAsync(request.Tenant, ct),
            Calendar = calendar,
            Expiry = expiry,
            OpenedAt = request.OpenedAt,
            PolicyVersion = evaluator.Version,
            Channel = request.Channel,
            Subject = request.Subject,
            ScopePaths = request.ScopePaths,
            SecuritySensitive = request.SecuritySensitive,
            OverlapAcknowledgementRequired = request.OverlapRef is not null,
            QuarantineAcknowledgementRequired = request.QuarantineRef is not null,
            PriorApproverOids = request.PriorApproverOids,
            Budget = request.Budget,
        };
        PolicyLog.GateSnapshotted(logger, request.GateId, request.Kind.ToString(), spec.Quorum, eligible.Count, evaluator.Version);
        return spec;
    }

    // The people the CODEOWNERS file names for the scoped paths (a glob counts as a file below its literal prefix).
    private async Task<IReadOnlySet<string>> ScopeOwnersAsync(RepoId repo, IReadOnlyList<string> scopePaths, CancellationToken ct)
    {
        CodeOwnersFile file = await codeOwners.GetAsync(repo, null, ct);
        var handles = scopePaths.SelectMany(p => file.OwnersOf(Paths.Glob.HasWildcard(p) ? Paths.Glob.LiteralPrefix(p) + "__any__" : p)).Distinct().ToList();
        return await directory.ResolveHandlesAsync(handles, ct);
    }

    // CODEOWNERS of the scoped paths intersected with grp-autodev-approvers-<team>; a TL must also be a CODEOWNER.
    private async Task<Dictionary<string, IReadOnlyList<ActorRole>>> PlanApproversAsync(PolicyEvaluator evaluator, IReadOnlySet<string> owners,
        IReadOnlyDictionary<string, IReadOnlyList<ActorRole>> teamRoles, string team, CancellationToken ct)
    {
        IReadOnlySet<string> approvers = await directory.GetGroupMembersAsync(evaluator.ApproverGroup(team), ct);

        var eligible = new Dictionary<string, IReadOnlyList<ActorRole>>(StringComparer.Ordinal);
        void Add(string oid, ActorRole role) =>
            eligible[oid] = eligible.TryGetValue(oid, out IReadOnlyList<ActorRole>? roles) ? roles.Append(role).Distinct().ToList() : [role];

        foreach (string oid in owners.Where(approvers.Contains)) Add(oid, ActorRole.PlanApprover);
        foreach (var (oid, roles) in teamRoles)
        {
            foreach (ActorRole role in roles)
            {
                if (role == ActorRole.TechLead && !owners.Contains(oid)) continue;
                Add(oid, role);
            }
        }
        return eligible;
    }

    private static void AddContextualRole(Dictionary<string, IReadOnlyList<ActorRole>> eligible, string oid, ActorRole role)
    {
        if (string.IsNullOrEmpty(oid)) return;
        eligible[oid] = eligible.TryGetValue(oid, out IReadOnlyList<ActorRole>? roles) ? roles.Append(role).Distinct().ToList() : [role];
    }

    private async Task<RiskInput> PlanInputAsync(RiskPolicyRequest request, string repo, CancellationToken ct)
    {
        JsonElement option = await OptionAsync(request.TargetRef, request.OptionId, ct);
        int estimated = option.Int("estimatedLines") ?? request.EstimatedLines ?? 0;
        return new RiskInput(repo, RiskSubject.Plan, request.Kind, [.. option.Strings("scopePaths"), .. option.Strings("newFiles")], estimated)
        {
            NewDependencies = option.Strings("newDependencies"),
            BreakingContract = Breaking(option.Strings("contractChanges")),
            InjectionFlagged = request.InjectionFlagged,
            EstimatedLines = estimated,
        };
    }

    // The option the request names, else the plan's recommendation.
    private async Task<JsonElement> OptionAsync(ArtifactRef planRef, string? optionId, CancellationToken ct)
    {
        JsonElement plan = await ArtifactJsonReader.ReadAsync(artifacts, planRef, ct);
        string? id = optionId ?? plan.String("recommended");
        JsonElement option = plan.TryGetProperty("options", out JsonElement options) && options.ValueKind == JsonValueKind.Array
            ? options.EnumerateArray().FirstOrDefault(o => o.String("id") == id)
            : default;
        return option.ValueKind == JsonValueKind.Object ? option : throw new InvalidDataException("The plan has no option with the requested ID");
    }

    private static bool Breaking(IReadOnlyList<string> contractChanges) =>
        contractChanges.Any(c => c.Contains("breaking", StringComparison.OrdinalIgnoreCase));

    private async Task<RiskInput> ChangesetInputAsync(RiskPolicyRequest request, string repo, PolicyEvaluator evaluator, CancellationToken ct)
    {
        ParsedDiff diff = UnifiedDiffParser.Parse(await ArtifactJsonReader.ReadTextAsync(artifacts, request.TargetRef, ct));
        var newDependencies = diff.Files
            .Where(f => PathPolicy.IsProjectFile(f.Path) || PathPolicy.IsCentralPackageFile(f.Path))
            .SelectMany(f => BuildFileInspector.UnplannedPackages(f.Added.Select(l => l.Text), []))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var loggingPaths = diff.Files.Where(f => f.Added.Any(l => LoggingCall(l.Text))).Select(f => f.Path).ToList();
        PathPolicy paths = evaluator.Paths(repo);
        bool contractEdit = diff.Files.Any(f => paths.IsPublicContract(f.Path));
        // Section 5.3: a public error code, status code or OpenAPI change must be listed in the approved option's
        // contractChanges, else ScopeViolation; a listed edit is tiered as the plan was. Without the option, any edit is High.
        // TODO(spec §5.3): match each changed code or response to its own contractChanges entry; any listed change covers every edit today.
        IReadOnlyList<string>? listed = request.ApprovedOptionRef is { } optionRef
            ? (await OptionAsync(optionRef, request.OptionId, ct)).Strings("contractChanges")
            : null;
        bool unlisted = contractEdit && listed is { Count: 0 };
        return new RiskInput(repo, RiskSubject.Changeset, request.Kind, diff.Paths, diff.DiffLines)
        {
            NewDependencies = newDependencies,
            BreakingContract = contractEdit && (listed is null || unlisted || Breaking(listed)),
            UnlistedContractChange = unlisted,
            InjectionFlagged = request.InjectionFlagged,
            LoggingPaths = loggingPaths,
            ApprovedTier = request.ApprovedTier,
            ApprovedScope = request.ApprovedScope,
            EstimatedLines = request.EstimatedLines,
        };
    }

    private static bool LoggingCall(string line) =>
        line.Contains("Log", StringComparison.Ordinal) && (line.Contains("logger", StringComparison.OrdinalIgnoreCase) ||
            line.Contains(".Log", StringComparison.Ordinal) || line.Contains("Console.Write", StringComparison.Ordinal));

    // policy.routing and plan.risk embed model-derived values (catalog-checked component, agent and plan paths), so they
    // keep the registry's untrusted-derived label and are spotlighted for every later model call (finding HYG-5).
    private async Task<ArtifactRef> WriteAsync(ArtifactScope scope, string type, object body, IReadOnlyList<ArtifactRef> inputs, CancellationToken ct)
    {
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(body, ArtifactJson.Options);
        var write = new ArtifactWrite(scope, type, Producer, time.GetUtcNow(), inputs, DataClass: DataClasses.Decision);
        StoredArtifact stored = await artifacts.PutAsync(write, content, ct);
        return stored.Ref;
    }

    private static object Describe(RouteOutcome route) => new
    {
        route.InScope,
        route.OutOfScopeReason,
        autonomy = route.Autonomy.ToString(),
        repo = route.Repo?.Repo,
        team = route.Repo?.Team,
        route.Component,
        route.Lobs,
        route.SecuritySensitive,
        route.ForkOwner,
    };

    private static IEnumerable<ArtifactRef> Optional(ArtifactRef? artifact) => artifact is null ? [] : [artifact];

    private static Activity? StartSpan(string policyVersion, string rule)
    {
        Activity? span = AutoDevTelemetry.Source.StartActivity(SpanNames.PolicyEvaluate);
        span?.SetTag(TelemetryAttributes.PolicyVersion, policyVersion);
        span?.SetTag(TelemetryAttributes.PolicyRule, rule);
        return span;
    }

    private static CancellationToken CancellationTokenOf() =>
        ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : CancellationToken.None;
}
