# AutoDev

AutoDev turns a Slack or Teams bug report or feature request into a **draft GitHub pull request**. It triages the
report, investigates the code, reproduces the bug, plans a fix, asks a human to approve the plan, implements it,
verifies it and opens a draft PR. Humans review and merge; AutoDev never merges, marks a PR ready or deploys.

This folder is the .NET 10 implementation of the design in `design/spec.md` (the spec, one level up). It is a
**scaffold**: the deterministic core is real code with tests, every external system sits behind an interface, and
whatever is not built yet throws `TODO(spec §x.y)` or is gated off. See [what is real today](#what-is-real-today).

## Where the workflow lives and where agents run

The cycle is **not** one agentic loop. A deterministic Temporal workflow makes every decision; models do narrow,
budgeted jobs inside it (spec Section 2).

| Concern | Runs in | Task queue |
|---|---|---|
| Case state machine, human gates, repo leases | `autodev-orchestrator`: `CaseWorkflow` (one per chat thread), `HumanGateWorkflow`, `RepoCoordinatorWorkflow` | `autodev.orchestration` |
| The seven phases (Intake, Investigation, Planning, Implementation, Verification, Publish, Learning) and the ops workflows | `autodev-phases` | `autodev.phases` |
| Four bounded agents: Investigator, ImpactAnalyst, Reproducer, Implementer | `agent-runner-explore`, `agent-runner-implement`: each agent run is one heartbeating activity | `autodev.agents.explore`, `autodev.agents.implement` |
| Agent tool execution | A single-use Kata VM sandbox pod running `sandboxd`: no credentials, deny-all egress, the repo delivered as a git bundle | gRPC from the agent runner |
| Ten single-call LLM steps (triage, planning, critique, review, narration, ...) | `autodev-llm-steps`, through `autodev-llm-gateway` | `autodev.llm` |
| Chat, Jira, redaction, policy, artifacts, ledger | `autodev-integrations` | `autodev.integrations` |
| GitHub writes (fork branch, commit, draft PR, reviewers) | `autodev-github-writer` | `autodev.github-write` |
| Sandboxes, repo bundles, verification builds | `autodev-sandbox-controller`, `repo-fetcher`, `verify-runner` | `autodev.sandbox`, `autodev.verify` |
| Webhooks, inbox, approvals | `autodev-ingress`, `autodev-dispatcher`, `autodev-approval-signer` | Temporal client only |

No agent calls another agent, talks to a person or picks the next phase. Every external write is an idempotent
activity, and a human approves the plan (bound to its SHA-256, file scope, base SHA and verified identity) before any
code is written. [docs/architecture.md](docs/architecture.md) has the full picture.

## Project map

| Path | What it is |
|---|---|
| `src/AutoDev.Contracts` | Records, activity interfaces, task queues, IDs, error types, the payload codec. `CATALOG.md` lists every workflow and activity. |
| `src/AutoDev.Workflows` | `CaseWorkflow`, `HumanGateWorkflow`, `RepoCoordinatorWorkflow`, the 7 phase workflows and the ops workflows. No I/O. |
| `src/AutoDev.Hosts.Orchestrator`, `src/AutoDev.Hosts.Phases` | Worker hosts for `autodev.orchestration` and `autodev.phases`. |
| `src/AutoDev.Hosts.Workers` | One activity-worker host; configuration selects the pool (integrations, GitHub writer, LLM steps, agent runners, sandbox, verify, FinOps). |
| `src/AutoDev.Activities.Integrations` | Slack and Teams (`IChatChannel`), Jira, redaction and DLP, artifacts, ledger, control, repo leases. |
| `src/AutoDev.Activities.GitHubWriter`, `src/AutoDev.GitHubApps` | Writer GitHub App: Git Data API commits to the bot-org fork, draft PRs. Shared App JWT and installation tokens. |
| `src/AutoDev.Activities.LlmSteps`, `src/AutoDev.LlmGateway` | The single-call LLM steps on the official `Anthropic` SDK, and the YARP gateway with priority lanes and budgets. |
| `src/AutoDev.Agents` | The agent harness: model turns, Policy Enforcement Point, checkpoints, transcripts, sandbox client. |
| `src/AutoDev.Policy` | The deterministic `PolicyEvaluator` over the `autodev-policy` YAML: routing, risk tiers, approvers, budgets, tools. |
| `src/AutoDev.Sandbox.Controller`, `src/AutoDev.Sandbox.Daemon` | Pod life cycle, repo bundles, verification; `sandboxd`, the gRPC server inside each sandbox. |
| `src/AutoDev.Ingress`, `src/AutoDev.Dispatcher`, `src/AutoDev.ApprovalSigner`, `src/AutoDev.Edge.Security` | The edge: signature checks, the inbox, update-with-start, and the only service that mints approval tokens. |
| `src/AutoDev.Portal`, `src/AutoDev.Governor` | Operator portal (dossier, approvals with step-up, parking lot, kill switch) and the Governor GitHub App. |
| `src/AutoDev.Data`, `src/AutoDev.Observability` | PostgreSQL stores and migrations, the artifact store; OpenTelemetry wiring, log event IDs, health checks. |
| `src/AutoDev.ReplayRunner` | The in-VNet replay service behind the CI replay gate. |
| `aspire/AutoDev.AppHost` | Local mode: Temporal dev server, PostgreSQL, Redis and every service, in one command. |
| `config/` | Sample `autodev-config` (prompts, schemas, step registry) and `autodev-policy` (routing, risk maps, approvals). |
| `tests/` | xunit.v3 test projects on Microsoft.Testing.Platform, plus `AutoDev.Evals` (the AutoDev-Bench runner). |
| `deploy/` | Kustomize base and overlays for AKS; `deploy/sandbox` holds the sandbox isolation manifests. |
| `docs/` | Architecture, local development, configuration, operations, security and the generated backlog. |

## Build and test

You need the .NET SDK named in `global.json` (10.0.401, roll-forward to the latest feature band) and, for the
PostgreSQL tests and Local mode, Docker.

```bash
dotnet build AutoDev.sln                          # warnings are errors (Directory.Build.props)
dotnet test --solution AutoDev.sln                # every test project
dotnet test --project tests/AutoDev.Workflows.Tests
```

- Tests run on Microsoft.Testing.Platform. Always pass `--project` or `--solution`; plain `dotnet test` does not work.
  Do not pass build flags such as `-nologo` to `dotnet test`: they reach the test app and it runs zero tests.
- **PostgreSQL tests** (in `AutoDev.Contracts.Tests`) skip unless `AUTODEV_TEST_PG` holds a connection string to a
  throwaway database:

  ```bash
  docker run -d --rm --name autodev-pg-$USER -e POSTGRES_PASSWORD=dev -p 55432:5432 postgres:17
  export AUTODEV_TEST_PG="Host=localhost;Port=55432;Username=postgres;Password=dev;Database=postgres"
  dotnet test --project tests/AutoDev.Contracts.Tests
  docker stop autodev-pg-$USER
  ```

- **Replay tests** replay the golden histories in `tests/AutoDev.Replay.Tests/Histories`. After an intended workflow
  change, regenerate them with `AUTODEV_REGENERATE_HISTORIES=1 dotnet test --project tests/AutoDev.Replay.Tests` and
  review the diff.
- **Evals bench** (deterministic graders, release gates; exit code 0 when every gate passes):
  `dotnet run --project tests/AutoDev.Evals -- --out eval-out`.
- **Docs:** `python3 docs/tools/make-backlog.py` and `python3 docs/tools/make-config.py` regenerate
  [docs/backlog.md](docs/backlog.md) and [docs/configuration.md](docs/configuration.md).

CI (`.github/workflows/ci.yml`) runs the same build and tests with a PostgreSQL service container, the replay tests,
a vulnerable-package gate, the Evals bench, manifest checks and a backlog summary.

## Run Local mode

```bash
dotnet run --project aspire/AutoDev.AppHost
```

The AppHost starts a Temporal dev server, PostgreSQL, Redis and every AutoDev service with `AutoDev:Mode=Local`, and
opens the Aspire dashboard (`http://localhost:15180`). Local mode uses fake chat, Jira and GitHub clients, a scripted
Claude client, a file-system artifact store and local `sandboxd` processes, and generates fresh signing keys for each run,
so it needs no secrets. Build the solution first: the local sandbox launcher runs the built `sandboxd` assembly. Send a report through the Local-only ingress endpoint
`POST /dev/messages` and follow the case in the portal and the Temporal UI. See
[docs/local-development.md](docs/local-development.md).

## Production prerequisites

Production needs all of the following. Items the spec marks "verify before build" are confirmed in writing first.

- **Azure (spec decision 17):**
  - AKS with workload identity, the Key Vault Secrets Store CSI driver, KEDA (2.21 or later), Azure CNI powered by
    Cilium with Advanced Container Networking Services (FQDN egress), cert-manager with its CSI driver, and a tainted
    Azure Linux node pool with Pod Sandboxing (`kata-vm-isolation`).
  - Key Vault (plus Managed HSM for the approval-signing key; a separate PIM-gated vault for the Claude Admin key),
    PostgreSQL Flexible Server (zone-redundant, geo-replica), Azure Cache for Redis, Blob Storage with the `clean` and
    `restricted` containers and WORM on approvals and ledger anchors, App Configuration for kill-switch flags,
    Front Door with WAF, Azure Bot Service, Azure Monitor, Managed Prometheus and Grafana, and Microsoft Sentinel.
  - Entra ID: one workload identity per worker pool, the `grp-autodev-approvers-<team>` groups, PIM roles for
    break-glass and kill switches, and Conditional Access for portal step-up.
- **Temporal Cloud:** one namespace per tenant and environment (for example `autodev-ssi-core-prod`), an API key per
  namespace and AES-256 payload codec keys, all in Key Vault. Temporal never receives PHI: payloads are references only
  and are encrypted.
- **Claude API, first party, in a HIPAA-ready organization under a BAA:** one organization per legal entity, GA features
  only (no betas in production), model `claude-opus-5-5` with explicit effort per step, one API key per workspace in Key
  Vault readable only by the LLM gateway, and the Admin key isolated in `autodev-finops`.
- **GitHub, bot-org fork PRs:** a bot organization (for example `ssi-autodev`) holding a fork per target repo; the
  Writer App installed on both organizations, with Contents write only on the forks; the Governor App posting the
  required `autodev/governance` check; target repos with fork-PR workflows on, write tokens off, secrets off and
  approval required; "Restrict updates" and tag rulesets that never list the Writer.
- **Slack and Teams apps** with mention-only scopes, and Jira Cloud (informed, never on the critical path).

`deploy/` has the Kubernetes manifests; [deploy/README.md](deploy/README.md) lists the order and the cluster add-ons.

## What is real today

**Real, tested code:** the workflow spine and transition table, gate validation (token signature, `dec` claim, digest,
nonce, roles, separation of duties, step-up), the repo coordinator, the policy evaluator, the agent harness with its
Policy Enforcement Point and checkpoints, `sandboxd` tool confinement, Slack, Teams, GitHub and portal signature
checks, the approval signer, ingress, dispatcher, the in-process PHI, PII and secret detector, outbound DLP, the
hash-chained ledger and PostgreSQL stores, the Octokit GitHub writer and reader, Jira REST, the Anthropic LLM steps,
the LLM gateway, FinOps cost reconciliation and the Kubernetes sandbox provisioner.

**Fakes, Local mode and tests only:** in-memory stores and artifact store, fake chat, Jira and GitHub clients, the
scripted Claude client, the in-memory sandbox, the portal's developer sign-in (it shows a banner), and generated signing
keys.

**Not built yet (throws or is gated off in Production):**
- Claude API key rotation through the Admin API; the synthetic probe; the 14-day revert watch.
- The portal's Production trusted-key source (resume pre-check), the per-case portal ACL, and the Governor's
  spec 8.4 rules (governed PRs get a failing check until they exist).
- `autodev-github-proxy` and the Temporal codec server have no project yet; `deploy/` reserves their manifests.
- The Presidio and Azure Language PII containers; the in-process detector is the only one wired.
- Several items depend on vendor confirmation, such as Workload Identity Federation to the Claude API.

Every deferred item carries a `TODO(spec §x.y)` or `VERIFY(spec §x.y)` marker. **[docs/backlog.md](docs/backlog.md)**
lists them all by spec section, with counts.

## More documentation

- [docs/architecture.md](docs/architecture.md): queues, deployments, trust zones, the case life cycle, every service.
- [docs/local-development.md](docs/local-development.md): running and debugging locally.
- [docs/configuration.md](docs/configuration.md): every `AutoDev:*` setting (generated).
- [docs/operations.md](docs/operations.md): kill switches, parking and resume, replay, key rotation, re-runs.
- [docs/security.md](docs/security.md): approvals, actor tokens, envelopes, PHI handling, sandbox isolation.
- [docs/backlog.md](docs/backlog.md): every TODO and VERIFY marker (generated).
- [deploy/README.md](deploy/README.md): Kubernetes manifests and cluster prerequisites.
