# Architecture

AutoDev is a **deterministic spine with bounded agentic steps** (spec Sections 1 to 4). Durable Temporal workflow code
decides every transition, holds every human wait and schedules every external write. LLM steps and agents are narrow,
budgeted, sandboxed functions that turn typed input artifacts into typed output artifacts. No model or agent chooses
the next phase.

- [Topology](#topology)
- [Task queues](#task-queues)
- [Deployments and services](#deployments-and-services)
- [Trust zones](#trust-zones)
- [The case life cycle](#the-case-life-cycle)
- [Artifacts, payloads and data stores](#artifacts-payloads-and-data-stores)
- [Observability](#observability)

## Topology

```
Slack / Teams / GitHub
   |  signed requests (Slack HMAC v0, Bot Connector JWT, X-Hub-Signature-256)
   v
autodev-ingress ---- raw body --> Blob "restricted" (envelope-encrypted)
   |   \-- clicks --> autodev-approval-signer (re-verifies the raw request, mints a VerifiedActor token)
   v
PostgreSQL inbox (metadata only) --> autodev-dispatcher --> Temporal: update-with-start | update | signal
                                                                 |
CaseWorkflow  (one per chat thread; AutoUpgrade; autodev.orchestration)
  owns the state machine, the budget, every human wait, every case-level chat, Jira and PR-comment write
  |- IntakeWorkflow -> InvestigationWorkflow -> PlanningWorkflow          (Pinned; autodev.phases; no external writes)
  |- ImplementationWorkflow <-> VerificationWorkflow (at most 3 attempts)  (Pinned; autodev.phases; no external writes)
  |- PublishWorkflow (fork branch, commit, draft PR, reviewers)            (Pinned; the only GitHub code writer)
  |- LearningWorkflow (ParentClosePolicy.Abandon)
  |- HumanGateWorkflow: Clarification | DuplicateConfirmation | PlanApproval | ScopeChange | Escalation | BudgetExtension
  '- RepoCoordinatorWorkflow (one per repo; AutoUpgrade): write leases, path-overlap check, soft path claims

Activities run on per-queue worker pools:
  autodev.integrations   chat, Jira, ingest and DLP, policy, artifacts, ledger, leases     -> Slack, Teams, Jira, Graph
  autodev.github-write   Writer GitHub App                                               -> autodev-github-proxy -> GitHub
  autodev.llm            ten single-call LLM steps                                       -> autodev-llm-gateway -> Claude API
  autodev.agents.*       four agents (one heartbeating activity per run)                 -> gateway, sandboxd (gRPC, mTLS)
  autodev.sandbox        pod life cycle, repo bundles, evidence, changesets               -> Kubernetes API, GitHub (read)
  autodev.verify         ConfirmRepro, RunVerification, ValidateChangeset in fresh pods  -> sandboxd
  autodev.finops         cost reconciliation, Claude key rotation                         -> Claude Admin API
```

## Task queues

Queue names are exact (`AutoDev.Contracts.TaskQueues`); the full activity list is in
[`src/AutoDev.Contracts/CATALOG.md`](../src/AutoDev.Contracts/CATALOG.md).

| Queue | Worker deployment | What runs there |
|---|---|---|
| `autodev.orchestration` | `autodev-orchestrator` | `CaseWorkflow`, `HumanGateWorkflow`, `RepoCoordinatorWorkflow` |
| `autodev.phases` | `autodev-phases` | The 7 phase workflows; the ops workflows on Temporal Schedules (`OpsSweeperWorkflow` every 5 min, `SyntheticProbeWorkflow` every 30 min, `OutcomeSweepWorkflow`, `OutboundPhiSweepWorkflow`, `CostReconciliationWorkflow`, `RetentionWorkflow`) |
| `autodev.integrations` | `autodev-integrations` | Chat, Jira, `IngestHumanText` redaction steps, outbound DLP, artifacts and artifact facts, ledger, control (kill switch, trusted keys, budgets), repo leases and drift, work context, policy evaluation, ops |
| `autodev.github-write` | `autodev-github-writer` | `CreateBranchAndCommit`, `OpenDraftPullRequest`, `UpdatePullRequest`, `RequestReviewers`, `PostPrComment`, `AddPrLabels`, `RequestCiRerun`, `FetchPrState` |
| `autodev.llm` | `autodev-llm-steps` | `RunLlmStep` for the 10 steps (content-safety-screen, intake-triage, duplicate-judge, diagnosis-synthesizer, solution-planner, plan-critic, change-reviewer, pr-narrator, ci-triage, retrospective-analyst) |
| `autodev.agents.explore` | `agent-runner-explore` | Investigator, ImpactAnalyst, Reproducer |
| `autodev.agents.implement` | `agent-runner-implement` | Implementer |
| `autodev.sandbox` | `sandbox-controller` | `AcquireSandbox`, `ReleaseSandbox`, `PinRepo`, `BuildRepoMap`, `ValidateEvidence`, `ExtractChangeset` |
| `autodev.verify` | `verify-runner` | `ConfirmRepro`, `RunVerification`, `ValidateChangeset` |
| `autodev.finops` | `autodev-finops` | `FetchClaudeCostReport`, `ReconcileCostLedger`, `RotateClaudeApiKey` |

**Rules every queue follows** (spec 4.2 and 4.9):
- Workflow code does no I/O and uses only `Workflow.*` time, randomness and concurrency. Every lambda passed to an
  activity or child call is an expression tree.
- Every child sets `ParentClosePolicy` and has no retry policy; every activity sets `MaximumAttempts` or
  `ScheduleToCloseTimeout` (`ActivityOptionsCatalog`).
- Business outcomes (failing tests, refusal, budget exhausted, suspected injection, incomplete) are return values,
  never exceptions. Temporal retries only infrastructure faults.
- Payloads are records of `ArtifactRef`s, under 256 KB, encrypted by the AES-256-GCM payload codec.
- Fairness: `fairnessKey = tenant/LOB` on the agent queues, so one LOB cannot starve the others.

## Deployments and services

Every service is a .NET 10 host. The eight activity pools are one executable, `AutoDev.Hosts.Workers`, run once per
deployment with `AutoDev:Worker:Roles` naming its single role; each role registers only its own libraries and refuses
another role's settings. Kubernetes manifests are in [`deploy/`](../deploy/README.md); the sandbox pods themselves are in
[`deploy/sandbox`](../deploy/sandbox/README.md). Min and max replicas come from spec Section 10.1.

| Deployment | Project | Job | Holds (all from Key Vault) | Reaches | Replicas, scaling |
|---|---|---|---|---|---|
| `autodev-ingress` | `AutoDev.Ingress` | Slack events and interactivity, Teams bot endpoint, GitHub webhooks. Verifies signatures, writes the raw body to `restricted` and a metadata-only inbox row, acknowledges within 3 s; opens the Slack comment modal | Slack signing secret and bot token (modal only), GitHub webhook secret | Blob `restricted`, PostgreSQL, approval signer, Slack API | 3 to 12, HPA on RPS and CPU, multi-zone |
| `autodev-dispatcher` | `AutoDev.Dispatcher` | Relays inbox rows to Temporal as refs only (update-with-start on `case/{caseId}`), signs `RegisterMessage` and webhook envelopes, resolves requesters | Envelope signing key (sign-only use), Temporal API key and payload keys | Temporal, PostgreSQL, Microsoft Graph | 2 to 6, HPA on inbox lag |
| `autodev-approval-signer` | `AutoDev.ApprovalSigner` | Re-verifies each raw click or portal ID token, resolves the Entra object ID and live groups, mints 5-minute ES256 `VerifiedActor` tokens; ledgers every mint and rejection | The only identity allowed to use the Managed HSM signing key | Managed HSM, Graph, PostgreSQL | 2 (fixed) |
| `autodev-orchestrator` | `AutoDev.Hosts.Orchestrator` | Workflow worker, Worker Deployment `autodev-orchestrator`; ships rarely, behind the replay gate | Temporal API key, payload keys | Temporal only | 2 to 6, KEDA `temporal` (workflow queue, versioned) |
| `autodev-phases` | `AutoDev.Hosts.Phases` | Workflow worker, Worker Deployment `autodev-phases`; may ship daily | Temporal API key, payload keys | Temporal only | 2 to 8, KEDA `temporal` |
| `autodev-integrations` | `AutoDev.Hosts.Workers`, role `integrations` | `autodev.integrations` activities | Slack and Teams bot credentials, Jira token, lease-signing key, reader App key | Slack, Teams, Jira, Graph, GitHub (read), PostgreSQL, Blob | 2 to 6, KEDA activity backlog 20 |
| `autodev-github-writer` | `AutoDev.Hosts.Workers`, role `github-write` | `autodev.github-write` activities; the only GitHub write path | The Writer App key (non-exportable; Key Vault signs the JWT) | `autodev-github-proxy` only | 1 to 3, KEDA activity backlog |
| `autodev-github-proxy` | none yet (TODO) | TLS-terminating forward proxy with the Writer's API allowlist; denies merge, ready-for-review, releases, dispatches and ref deletes | Nothing | GitHub | 2, fixed |
| `autodev-llm-steps` | `AutoDev.Hosts.Workers`, role `llm` | `autodev.llm` | Nothing (the gateway injects the credential) | LLM gateway, PostgreSQL, Blob | 2 to 10, KEDA activity backlog 20 |
| `agent-runner-explore` | `AutoDev.Hosts.Workers`, role `agents-explore` | `autodev.agents.explore`; heartbeats every 30 s | mTLS client certificate, run-token key | LLM gateway, sandbox pods, controller attempt API, PostgreSQL, Blob | 2 to 12, KEDA activity backlog 2 |
| `agent-runner-implement` | `AutoDev.Hosts.Workers`, role `agents-implement` | `autodev.agents.implement` | Same | Same | 2 to 12, KEDA activity backlog 2 |
| `autodev-llm-gateway` | `AutoDev.LlmGateway` | YARP proxy: feature allowlist, priority lanes P0 to P3, token buckets, budget admission, K3 deny-all | The only Claude inference keys (one per workspace) | Claude API, Redis | 3 to 10, HPA on RPS |
| `autodev-finops` | `AutoDev.Hosts.Workers`, role `finops` | `autodev.finops`; Temporal Schedules only | The only Claude Admin key (separate, PIM-gated vault) | Claude Admin API, PostgreSQL | 1 (fixed) |
| `sandbox-controller` | `AutoDev.Hosts.Workers`, role `sandbox` | `autodev.sandbox`: creates, leases and reaps single-use Kata pods, builds and streams repo bundles (`repo-fetcher` runs in this process today), serves the attempt API (`POST /internal/sandboxes/reacquire`, mTLS) | Run-token key, mTLS client certificate, `contents: read` App token (repo-fetcher) | Kubernetes API, sandbox pods, GitHub (read, through the proxy) | 2 to 4 |
| `verify-runner` | `AutoDev.Hosts.Workers`, role `verify` | `autodev.verify`: builds and tests in fresh pods | Run-token key, mTLS client certificate, `contents: read` App token (repo bundles) | Kubernetes API, sandbox pods | 2 to 8, KEDA activity backlog |
| `autodev-portal` | `AutoDev.Portal` | Case dossier, approvals with step-up MFA, parking lot, re-runs, kill switch, Glass Box audit view | OIDC client credential, kill-switch signing key (sign-only) | Temporal, PostgreSQL, Blob, approval signer | 2 (fixed) |
| `autodev-governor` | `AutoDev.Governor` | Separate GitHub App posting the required check `autodev/governance`; reconciles open PRs every 10 min | Governor App key | GitHub | 3 to 6, HPA, across zones |
| `autodev-replay-runner` | `AutoDev.ReplayRunner` | Replays recent production histories for the CI replay gate; answers pass or fail plus history IDs only | Read-only namespace key, payload keys | Temporal only (no internet) | 1 to 2 |
| Codec server | none yet (TODO) | Decrypts Temporal payloads for authorized operators (PIM) | Payload keys | n/a | n/a |
| Sandbox pods | `AutoDev.Sandbox.Daemon` (`sandboxd`) | Agent tools and verification builds, one run per pod, at most 2 h | Nothing: no token, no service-account token | Nothing (deny-all); the NuGet mirror only during controller-side restore | 1 run per pod; node pool 2 to 16 |

**Managed dependencies** (not in the cluster): Temporal Cloud (one namespace per tenant and environment), Azure Database
for PostgreSQL (inbox, outbox, thread map, read model, ledger, budgets, checkpoints index), Azure Cache for Redis (gateway
token buckets), Blob Storage (`clean` and `restricted`, separate CMKs, WORM for approvals and ledger anchors), Key Vault
and Managed HSM, App Configuration (kill-switch flags, 30 s refresh), Azure Bot Service, Front Door with WAF, Azure
Monitor, Managed Prometheus and Grafana, and Microsoft Sentinel.

**Worker versioning** (spec 4.8): workflow hosts use Worker Deployments with `BUILD_ID` as the build ID.
`CaseWorkflow` and `RepoCoordinatorWorkflow` are AutoUpgrade with `Workflow.Patched`; phases and gates are Pinned. Each
version keeps at least one replica (or KEDA `includeRunningWorkflowCount`) until its pinned workflows close.

## Trust zones

| Zone | Contains | Trusts | Key controls |
|---|---|---|---|
| Z0 SaaS edge | Slack, Teams, GitHub (and Actions runners), Jira | Nothing in AutoDev | Signed requests in; outbound writes only from integration and Writer activities after DLP; agent code reaches CI only as a cross-repo PR from the bot-org fork |
| Z1 Ingress | Front Door, WAF, `autodev-ingress` | Z0 only after verification | 5-minute replay window; allowlisted workspace, tenant and app IDs; AutoDev's own bots dropped; raw bodies only in `restricted` |
| Z2 Control plane | Dispatcher, approval signer, orchestrator, phase and integration workers, PostgreSQL, Temporal client | Signed `VerifiedActor` tokens, signed signal envelopes, policy releases | One workload identity per pool, each holding only its own secrets; encrypted payloads; unsigned state-changing signals dropped as security events |
| Z3 Model zone | `autodev-llm-gateway` to the Claude API | Workers with mTLS identity | Feature allowlist (no betas in production), budgets, lanes; the Admin key only in `autodev-finops` |
| Z4 Execution zone | Sandbox pods, NuGet mirror, bundle cache | Nothing: all code and repo content is untrusted | Kata VM, non-root, read-only root, seccomp, no tokens, IMDS blocked, deny-all egress, ingress only from the leasing runner, mTLS plus a per-run token, single use, 2 h maximum |
| Z5 Data zone | Blob `clean` and `restricted`, ledger, Key Vault | Workers by role | Separate CMKs; `restricted` readable only through PIM just-in-time access, every read ledgered |
| Z6 Operator zone | Portal, codec server, Temporal UI, Grafana | Entra ID with Conditional Access | Step-up MFA for High-tier approvals, kill-switch resume and break-glass; Temporal Write only through PIM |

In the cluster, Z1 to Z3 run in namespace `autodev` and Z4 in `autodev-sandbox`. NetworkPolicies in `deploy/` enforce
default-deny in both, with an explicit allow per deployment.

## The case life cycle

**States** (spec 4.3):
- **Active:** Received, Triaging, AwaitingClarification, AwaitingDuplicateConfirmation, Investigating (bug, feature or
  shadow), Planning, AwaitingApproval, AwaitingRepoLease, Implementing, Verifying, AwaitingScopeApproval,
  AwaitingBudgetApproval, Publishing, InReview, Revising, Escalated.
- **Overlays:** Paused (kill switch or operator) and Parked (infrastructure retries exhausted, with a park reason).
  Both remember the prior state.
- **Terminal:** Completed (merged), ClosedUnmerged, ProposalOnly, Rejected, Duplicate, OutOfScope, Stale, HandedOff,
  Cancelled, Abandoned, Observed (an L0 shadow run finished).

**Happy path** (spec 3.3):
1. A user mentions @AutoDev. Ingress verifies the request, stores the raw body in `restricted` and a metadata-only
   inbox row, and returns 200 within 3 s.
2. The dispatcher maps the thread to a case ID and calls update-with-start on `CaseWorkflow` (`case/{caseId}`,
   `RejectDuplicate`, update `RegisterMessage`). State is set in a `[WorkflowInit]` constructor.
3. `IntakeWorkflow` runs `IngestHumanText` (`StoreRawMessage`, `RedactAndScan`, `content-safety-screen`), then
   `intake-triage`, `duplicate-judge` and `EvaluateRoutingPolicy`.
4. `CaseWorkflow` links Jira and starts `InvestigationWorkflow`: pin the repo, build the bundle, the Investigator (or
   ImpactAnalyst) in a read-only sandbox, evidence validation, the Reproducer (`tests/**` overlay), `ConfirmRepro`
   (must fail 3 of 3 on base) and `diagnosis-synthesizer`. At autonomy L0 the case ends here as Observed.
5. `PlanningWorkflow` runs `solution-planner`, `plan-critic`, `EvaluateRiskPolicy` and `RenderProposal`, returning the
   proposal and the plan digest.
6. `FindOverlappingWork`, then `HumanGateWorkflow` (PlanApproval) posts the card. A click goes through ingress to the
   approval signer, which mints a `VerifiedActor` token; the dispatcher sends Update `SubmitDecision`, and the
   validator accepts or rejects it before anything reaches history.
7. `CheckBaseDrift`, a repo lease (renewed every 30 min), then up to 3 `ImplementationWorkflow` and
   `VerificationWorkflow` attempts (effort medium, high, then xhigh).
8. `PublishWorkflow` runs `pr-narrator`, `ScanOutbound` and `RenderProvenance`, commits to the bot-org fork through the
   Git Data API, opens the cross-repo draft PR and requests reviewers. The case continues-as-new into InReview.
9. GitHub webhooks become `CiEvent` and `PrEvent` hints; `CaseWorkflow` re-reads the PR with `FetchPrState` before any
   transition. Humans review and merge; the case closes, Jira transitions, and `LearningWorkflow` starts (Abandon).

**Bounds** (spec 4.5): 3 clarification rounds, 3 re-plans, 3 implement-and-verify attempts per approved plan (2 more once
on escalation), 2 scope changes, 1 publish head-mismatch re-implementation, 2 CI repairs, 3 PR revision rounds, and a
dollar cap per case by tier (Low $25, Medium $40, High $60) that opens a BudgetExtension gate.

**Waiting holds nothing.** Entering AwaitingScopeApproval, AwaitingBudgetApproval, Escalated, Paused or Parked
releases the repo lease and destroys the sandbox. Leaving it re-checks base drift, takes a new lease and rebuilds the
sandbox from the base SHA plus the stored patch. Notification writes never park a case: exhausted retries set
`NotificationDebt`, which `OpsSweeperWorkflow` reconciles.

## Artifacts, payloads and data stores

- **Artifacts** (spec Section 6): every phase output is an immutable, content-addressed artifact with a manifest and
  lineage, in Blob `clean` or `restricted` by data class. Temporal payloads carry `ArtifactRef{id, sha256, type}` only.
- **Re-runs** (spec 4.7): every phase is `RunAsync(PhaseInput)` over pinned inputs (repo SHA, redacted message
  artifacts, content-addressed prompts and schemas), so any phase can be re-run in Retry, Override or Rebase mode.
- **PostgreSQL** (`AutoDev.Data`, migrations in `src/AutoDev.Data/Migrations`): inbox and outbox (metadata only),
  thread-to-case map, case read model, idempotency keys, the hash-chained ledger, case transitions, budget ledger and
  holds, kill-switch state, checkpoints index, artifact index, resume assertions and outbound-post records.
- **Policy and prompts** are data, not code: `autodev-policy` (routing, risk maps, approvals, autonomy, budgets, tool
  policy) and `autodev-config` (prompts, schemas, step registry). Samples are in `config/`.

## Observability

- **One trace per phase run** (spec 7.2): `AutoDevTracingInterceptor` starts each phase child as a new root linked to
  the case, and `case_id` is on every span, log line, manifest, commit and PR.
- **Metadata only** (spec 7.7): no message text, prompts, completions, code or PHI in exported telemetry. Exceptions
  export as type plus `autodev.error_code`. The Anthropic SDK runs in metadata-only mode set in code, and start-up
  fails if any `ANTHROPIC_OPEN_TELEMETRY*` variable is set.
- **Logs** use source-generated `[LoggerMessage]` with event IDs from `AutoDev.Observability.LogEvents`.
- **Health:** web hosts serve `/healthz` (liveness) and `/readyz` (readiness, including the Temporal connection).
- **Export** goes to an OpenTelemetry Collector (redaction processor, tail sampling) through the standard
  `OTEL_EXPORTER_OTLP_*` variables, then to Azure Monitor and Managed Prometheus.
