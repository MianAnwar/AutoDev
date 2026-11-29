using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Policy.Paths;
using AutoDev.Policy.Rules;

namespace AutoDev.Policy.Evaluation;

/// <summary>
/// Pure, deterministic policy functions over one <see cref="PolicyBundle"/> (spec Sections 2.3 rows 9 and 21, 8.3 and
/// 8.4). Deny by default: an unknown repo is out of scope, a repo without a risk map is Restricted, and LLM signals can
/// raise a tier but never lower it. Every function returns a reason trace with rule IDs and metadata only.
/// </summary>
public sealed class PolicyEvaluator(PolicyBundle bundle)
{
    /// <summary>The trace rule recorded when a brief's component is not in the catalog and is ignored (finding HYG-5).</summary>
    public const string ComponentRejectedRule = "routing.component_rejected";

    /// <summary>The policy version stamped on every decision.</summary>
    public string Version => bundle.Version;

    /// <summary>The bundle this evaluator reads.</summary>
    public PolicyBundle Bundle => bundle;

    /// <summary>Path classes of <paramref name="repo"/>.</summary>
    public PathPolicy Paths(string repo) => new(bundle.Tools, bundle.FindRiskMap(repo));

    /// <summary>Eligibility, owners, autonomy and channels for a brief (<c>policy.routing</c>).</summary>
    public PolicyResult<RouteOutcome> Route(RouteInput input, DateTimeOffset now)
    {
        var trace = new ReasonTrace();
        // The component is model output: a value outside the catalog is ignored, never routed on or stored.
        string? brief = input.Component;
        if (brief is not null && !bundle.IsCatalogComponent(input.Repo, brief))
        {
            trace.Add(ComponentRejectedRule, "not_in_catalog");
            brief = null;
        }
        RouteOutcome OutOfScope(string reason, RepoRule? repo = null)
        {
            trace.Add("routing.out_of_scope", reason);
            return new RouteOutcome(false, reason, AutonomyLevel.L0, repo, brief, input.Lobs, false, null, null, repo?.OwningTeamPointer);
        }

        string? divested = input.Lobs.FirstOrDefault(l => bundle.Routing.DivestedLobs.Contains(l, StringComparer.OrdinalIgnoreCase));
        if (divested is not null) return new(OutOfScope("divested_lob"), trace.Steps);

        string? unknownLob = input.Lobs.FirstOrDefault(l => !bundle.Routing.AllowedLobs.Contains(l, StringComparer.OrdinalIgnoreCase));
        if (unknownLob is not null) return new(OutOfScope("lob_not_allowed"), trace.Steps);

        if (!bundle.Routing.SupportedKinds.Contains(input.Kind.ToString(), StringComparer.OrdinalIgnoreCase))
            return new(OutOfScope("kind_not_supported"), trace.Steps);

        RepoRule? repo = bundle.FindRepo(input.Repo);
        if (repo is null && brief is not null)
        {
            repo = bundle.Routing.Repos.FirstOrDefault(r => r.Components.Contains(brief, StringComparer.OrdinalIgnoreCase));
            if (repo is not null) trace.Add("routing.repo_from_component", repo.Repo);
        }
        if (repo is null) return new(OutOfScope("repo_not_in_catalog"), trace.Steps);
        trace.Add("routing.repo", repo.Repo);
        if (!repo.Allowlisted) return new(OutOfScope("repo_not_allowlisted", repo), trace.Steps);
        if (!string.Equals(repo.Tenant, input.Tenant, StringComparison.Ordinal)) return new(OutOfScope("tenant_mismatch", repo), trace.Steps);

        bool keywordHit = input.Summary is not null &&
            bundle.Routing.SecurityKeywords.Any(k => input.Summary.Contains(k, StringComparison.OrdinalIgnoreCase));
        bool securitySensitive = input.SecuritySensitive || keywordHit;
        if (securitySensitive) trace.Add("routing.security_sensitive", keywordHit ? "keyword" : "brief");

        AutonomyLevel autonomy = AutonomyFor(repo, ChangeClass.General, now, input.Synthetic, trace);
        string component = brief is not null && repo.Components.Contains(brief, StringComparer.OrdinalIgnoreCase) ? brief : repo.Components.FirstOrDefault() ?? "";
        IReadOnlyList<string> lobs = input.Lobs.Count > 0 ? input.Lobs : repo.Lobs;
        var outcome = new RouteOutcome(true, null, autonomy, repo, component, lobs, securitySensitive,
            securitySensitive ? bundle.Routing.AppSecChannel?.ToChannelRef() : null,
            autonomy == AutonomyLevel.L0 ? bundle.Routing.ShadowChannel?.ToChannelRef() : null,
            repo.OwningTeamPointer,
            bundle.ForkOwnerOf(repo));
        trace.Add("routing.in_scope", $"autonomy={autonomy}");
        return new(outcome, trace.Steps);
    }

    /// <summary>The autonomy for a repo and change class (Section 8.3); L3 applies only to pre-approved classes.</summary>
    public PolicyResult<AutonomyLevel> Autonomy(string repo, ChangeClass changeClass, DateTimeOffset now)
    {
        var trace = new ReasonTrace();
        RepoRule? rule = bundle.FindRepo(repo);
        if (rule is null) return new(AutonomyLevel.L0, trace.Add("autonomy.unknown_repo", repo).Steps);
        return new(AutonomyFor(rule, changeClass, now, synthetic: false, trace), trace.Steps);
    }

    private AutonomyLevel AutonomyFor(RepoRule repo, ChangeClass changeClass, DateTimeOffset now, bool synthetic, ReasonTrace trace)
    {
        if (synthetic)
        {
            trace.Add("autonomy.synthetic", "L0");
            return AutonomyLevel.L0;
        }
        DateOnly today = DateOnly.FromDateTime(now.UtcDateTime);
        if (repo.OnboardedAt is { } onboarded && onboarded.AddDays(bundle.Autonomy.NewRepoObserveDays) > today)
        {
            trace.Add("autonomy.new_repo", "L0");
            return AutonomyLevel.L0;
        }
        AutonomyLevel level = bundle.Autonomy.Repos.TryGetValue(repo.Repo, out RepoAutonomy? configured)
            ? configured.Classes.TryGetValue(changeClass, out AutonomyLevel byClass) ? byClass : configured.Default
            : bundle.Autonomy.Default;
        if (level == AutonomyLevel.L3 && changeClass == ChangeClass.General)
        {
            trace.Add("autonomy.l3_requires_preapproved_class", "L2");
            level = AutonomyLevel.L2;
        }
        trace.Add("autonomy.level", level.ToString());
        return level;
    }

    /// <summary>Docs-only or tests-only when every path is in that class; otherwise General.</summary>
    public ChangeClass Classify(string repo, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return ChangeClass.General;
        PathPolicy classes = Paths(repo);
        if (paths.All(classes.IsDocs)) return ChangeClass.DocsOnly;
        if (paths.All(classes.IsTest)) return ChangeClass.TestsOnly;
        return ChangeClass.General;
    }

    /// <summary>The deterministic risk tier, approvals and caps (Section 8.4), over a plan or an actual changeset.</summary>
    public PolicyResult<RiskOutcome> Risk(RiskInput input)
    {
        var trace = new ReasonTrace();
        RiskMap? map = bundle.FindRiskMap(input.Repo);
        PathPolicy classes = Paths(input.Repo);
        var protectedHits = new List<string>();
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        RiskTier tier = RiskTier.Low;

        if (map is null)
        {
            trace.Add("risk.no_risk_map", "Restricted");
            tier = RiskTier.Restricted;
        }
        else
        {
            foreach (string path in input.Paths)
            {
                string probe = Glob.HasWildcard(path) ? Glob.LiteralPrefix(path) + "__any__" : path;
                if (classes.IsProtected(probe) || classes.IsProtected(path))
                {
                    protectedHits.Add(path);
                    continue;
                }
                RiskTier pathTier = map.DefaultTier;
                bool matched = false;
                foreach (RiskRule rule in map.Rules.Where(r => Glob.MatchesAny(r.Paths, probe, ignoreCase: true)))
                {
                    pathTier = matched ? Max(pathTier, rule.Tier) : rule.Tier;
                    matched = true;
                    foreach (string tag in rule.Tags) tags.Add(tag);
                }
                if (classes.IsMigration(probe)) tags.Add("migration");
                tier = Max(tier, pathTier);
            }
            trace.Add("risk.paths", $"tier={tier};paths={input.Paths.Count}");
            if (protectedHits.Count > 0)
            {
                tier = RiskTier.Restricted;
                trace.Add("risk.protected_path", string.Join(',', protectedHits));
            }
        }

        if (tier != RiskTier.Restricted)
        {
            if (tags.Contains("consequential")) tier = Raise(tier, RiskTier.High, "risk.consequential_logic", trace);
            if (tags.Contains("dal-write") || tags.Contains("migration")) tier = Raise(tier, RiskTier.High, "risk.data_access_or_migration", trace);
            if (map is not null && input.LoggingPaths.Any(p => map.Rules.Any(r =>
                    r.Tags.Any(t => t is "phi" or "pii") && Glob.MatchesAny(r.Paths, p, ignoreCase: true))))
                tier = Raise(tier, RiskTier.Medium, "risk.logging_in_phi_or_pii_file", trace);
            if (input.Lines > (bundle.Budgets.DiffLineCaps.GetValueOrDefault(RiskTier.Medium, 400)))
                tier = Raise(tier, RiskTier.High, "risk.size.high", trace);
            else if (input.Lines > bundle.Budgets.DiffLineCaps.GetValueOrDefault(RiskTier.Low, 50))
                tier = Raise(tier, RiskTier.Medium, "risk.size.medium", trace);
            if (input.NewDependencies.Count > 0) tier = Raise(tier, RiskTier.High, "risk.new_dependency", trace);
            if (input.BreakingContract) tier = Raise(tier, RiskTier.High, "risk.breaking_contract", trace);
            if (input.SecuritySensitive) tier = Raise(tier, RiskTier.High, "risk.security_sensitive", trace);
            if (input.InjectionFlagged)
            {
                RiskTier raised = tier == RiskTier.Low ? RiskTier.Medium : RiskTier.High;
                tier = Raise(tier, raised, "risk.injection_flag_raises_one", trace);
            }
        }

        ChangeClass changeClass = Classify(input.Repo, input.Paths);
        ApprovalRequirement approvals = ApprovalsFor(tier, input.Kind, changeClass, trace);
        decimal caseCap = bundle.Budgets.CaseCapsUsd.GetValueOrDefault(tier == RiskTier.Restricted ? RiskTier.High : tier);
        int diffCap = DiffLineCap(tier, input.EstimatedLines);

        var outOfScope = new List<string>();
        bool exceedsTier = false, exceedsLines = false;
        if (input.Subject == RiskSubject.Changeset)
        {
            if (input.ApprovedScope is { } scope)
                outOfScope.AddRange(input.Paths.Where(p => !scope.Contains(p, StringComparer.Ordinal) && !classes.IsTest(p)));
            if (outOfScope.Count > 0) trace.Add("risk.out_of_scope", string.Join(',', outOfScope));
            if (input.ApprovedTier is { } approved)
            {
                exceedsTier = tier > approved;
                exceedsLines = input.Lines > DiffLineCap(approved, input.EstimatedLines);
                trace.Add("risk.against_approved", $"approved={approved};computed={tier};exceedsTier={exceedsTier};exceedsLines={exceedsLines}");
            }
            if (input.UnlistedContractChange) trace.Add("risk.unlisted_contract_change", "true");
        }

        trace.Add("risk.tier", tier.ToString());
        var outcome = new RiskOutcome(tier, changeClass, approvals, caseCap, diffCap, protectedHits, outOfScope, exceedsTier, exceedsLines, input.UnlistedContractChange);
        return new(outcome, trace.Steps);
    }

    /// <summary>The Section 8.4 row for a tier, kind and change class.</summary>
    public ApprovalRequirement ApprovalsFor(RiskTier tier, CaseKind kind, ChangeClass changeClass, ReasonTrace trace)
    {
        if (tier == RiskTier.Restricted)
        {
            trace.Add("approvals.restricted", "proposal_only");
            return ApprovalRequirement.ProposalOnly;
        }
        string key = tier.ToString() + (kind == CaseKind.Feature && tier is RiskTier.Medium or RiskTier.High ? "Feature" : "");
        TierApproval rule = bundle.Approvals.Tiers[key];
        bool excludeRequester = !rule.RequesterMayApprove.Contains(changeClass);
        trace.Add("approvals.row", $"{key};quorum={rule.Quorum};excludeRequester={excludeRequester}");
        return new ApprovalRequirement(rule.Quorum, rule.RoleSlots.Select(s => new RoleSlot(s.ToList())).ToList(), excludeRequester,
            rule.StepUp, rule.PortalOnly, rule.ExpiryBusinessDays, TimeSpan.FromDays(rule.ApprovalValidityDays), rule.Ladder);
    }

    /// <summary>The approval rule of any gate kind (Sections 4.6, 8.4 and 10.10).</summary>
    public PolicyResult<ApprovalRequirement> GateRequirement(GateFacts facts)
    {
        var trace = new ReasonTrace();
        ApprovalRequirement requirement;
        if (facts.Kind is GateKind.PlanApproval or GateKind.ScopeChange)
        {
            RiskDecision risk = facts.Risk ?? throw new ArgumentException("Plan and scope-change gates need the risk decision", nameof(facts));
            RiskTier tier = risk.Tier;
            if (tier == RiskTier.Restricted)
            {
                trace.Add("gate.restricted_decided_as_high", "portal_only");
                tier = RiskTier.High;
            }
            requirement = ApprovalsFor(tier, facts.CaseKind ?? CaseKind.Bug, risk.Class, trace);
        }
        else
        {
            GateRule rule = bundle.Approvals.Gates.TryGetValue(facts.Kind, out GateRule? configured)
                ? configured
                : throw new InvalidDataException($"approvals.yaml has no rule for gate {facts.Kind}");
            var slots = new List<RoleSlot> { new(rule.Roles.ToList()) };
            bool excludeRequester = facts.Kind is GateKind.Escalation or GateKind.BudgetExtension;
            if (facts.Kind == GateKind.BudgetExtension && facts.Budget is { } budget &&
                budget.NeedsEngineeringManager(budget.CurrentCapUsd + budget.RequestedIncrementUsd))
            {
                slots = [new RoleSlot([ActorRole.EngineeringManager])];
                trace.Add("gate.budget_above_twice_tier_cap", "engineering_manager");
            }
            requirement = new ApprovalRequirement(slots.Count, slots, excludeRequester, false, false, rule.ExpiryBusinessDays, TimeSpan.Zero, rule.Ladder);
            trace.Add("gate.rule", facts.Kind.ToString());
        }

        if (facts.SecuritySensitive && facts.Kind is GateKind.PlanApproval or GateKind.ScopeChange)
        {
            var slots = requirement.RoleSlots.Append(new RoleSlot([ActorRole.SecurityChampion])).ToList();
            requirement = requirement with { RoleSlots = slots, Quorum = slots.Count, PortalOnly = true };
            trace.Add("gate.security_sensitive", "sec_slot;portal_only");
        }
        return new(requirement, trace.Steps);
    }

    /// <summary>The business calendar of a team (the default when the team has none).</summary>
    public BusinessCalendar CalendarFor(string? team) =>
        (team is not null && bundle.Approvals.TeamCalendars.TryGetValue(team, out CalendarRule? rule) ? rule : bundle.Approvals.Calendar).ToCalendar();

    /// <summary>The approver group of a team: <c>grp-autodev-approvers-&lt;team&gt;</c>.</summary>
    public string ApproverGroup(string team) => bundle.Approvals.ApproverGroupPrefix + team;

    /// <summary>The diff cap by tier: Low 50, Medium 400, High the plan estimate plus 25% (Section 5.3).</summary>
    public int DiffLineCap(RiskTier tier, int? estimatedLines) => tier switch
    {
        RiskTier.Restricted => 0,
        RiskTier.High => (int)Math.Ceiling((estimatedLines ?? bundle.Budgets.DiffLineCaps.GetValueOrDefault(RiskTier.Medium, 400)) *
            (1 + bundle.Budgets.HighDiffCapPercentOverEstimate / 100.0)),
        _ => bundle.Budgets.DiffLineCaps.GetValueOrDefault(tier),
    };

    /// <summary>The per-run caps for an agent: the tighter of the requested caps and policy (policy never loosens).</summary>
    public AgentBudget AgentBudget(string agentName, AgentBudget requested)
    {
        if (!bundle.Budgets.Agents.TryGetValue(agentName, out AgentBudgetRule? rule)) return requested;
        return new AgentBudget(
            Math.Min(requested.ToolCalls, rule.ToolCalls),
            Math.Min(requested.InputTokens, rule.InputTokens),
            TimeSpan.FromMinutes(Math.Min(requested.WallClock.TotalMinutes, rule.WallClockMinutes)),
            Math.Min(requested.Usd, rule.Usd));
    }

    /// <summary>The tool allowlist of an agent; an agent without an entry gets no tools (deny by default).</summary>
    public IReadOnlyList<string> AllowedTools(string agentName) =>
        bundle.Tools.Agents.TryGetValue(agentName, out AgentTools? tools) ? tools.Tools : [];

    /// <summary>Fixed writable globs of an agent.</summary>
    public IReadOnlyList<string> WritableGlobs(string agentName) =>
        bundle.Tools.Agents.TryGetValue(agentName, out AgentTools? tools) ? tools.WritableGlobs : [];

    private static RiskTier Max(RiskTier a, RiskTier b) => a > b ? a : b;

    private static RiskTier Raise(RiskTier current, RiskTier floor, string rule, ReasonTrace trace)
    {
        if (current >= floor) return current;
        trace.Add(rule, floor.ToString());
        return floor;
    }
}
