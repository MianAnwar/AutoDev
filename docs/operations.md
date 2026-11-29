# Operations

Runbooks for operating AutoDev in production (spec Sections 4.6 to 4.8, 8.7, 10.5 to 10.8). Every action below that
changes a case or a switch is ledgered, and every state-changing Temporal Update carries a signed `VerifiedActor` token
that the workflow's validator checks against an action-specific role.

- [Kill switches (K1 to K4)](#kill-switches-k1-to-k4)
- [Parking and resume](#parking-and-resume)
- [Re-running a phase](#re-running-a-phase)
- [Replay and deploying workflow changes](#replay-and-deploying-workflow-changes)
- [Key and secret rotation](#key-and-secret-rotation)
- [Routine signals and sweeps](#routine-signals-and-sweeps)
- [Disaster recovery](#disaster-recovery)

## Kill switches (K1 to K4)

| Level | Effect | Who (PIM role `autodev-killswitch`) | Target time |
|---|---|---|---|
| **K1** Intake pause | New cases queue with a notice; running cases continue | OPS | under 1 min |
| **K2** Side-effect freeze | Chat, Jira and GitHub writes are refused (status notices only); cases move to Paused, releasing leases and sandboxes | OPS or SEC | under 1 min |
| **K3** Agent stop | Agent activities cancelled (within one 30 s heartbeat), sandboxes destroyed, the LLM gateway denies all calls | SEC or a CISO delegate | under 5 min |
| **K4** Credential revocation | GitHub App installations suspended; federation rules and bot tokens revoked | Incident commander | under 15 min |

Each level can be scoped globally or to a tenant, repo, chat channel, agent version or model.

**Engage K1 to K3** in the portal (**Kill switch** page; step-up sign-in). The portal records the switch in the
kill-switch store, ledgers it and, for K2 and K3, sends a signed batch `Pause` to the tenant's running cases; each
`CaseWorkflow` applies it only when the scope covers it. What reads the switch today:

| Check | Where |
|---|---|
| K1: defer new cases | `autodev-dispatcher` (`IntakeGate`, against the kill-switch store) |
| K2: refuse chat and Jira writes | `SideEffectGate` in `autodev-integrations`, on every write |
| K2+: Paused overlay | `CaseWorkflow` on the signed `Pause` signal; before implementing it re-checks `GetControlState` |
| K3: deny every model call | `autodev-llm-gateway` with `AutoDev:LlmGateway:DenyAll=true` |

Not built yet (see the backlog, §8.7): the App Configuration flag that every gateway reads (set
`AutoDev:LlmGateway:DenyAll` through configuration until then), the K3 batch-cancel of agent activities, and the K4
runbook scripts. Until the flag exists, engage K3 in the portal **and** set `DenyAll` on the gateway.

**Automatic trips** (`GuardrailService`, through the `RecordGuardrailEvent` activity; each event is ledgered once):
- more than 5 `dlp.blocked` events in an hour trip K2 for the tenant;
- `phi.egressed` (found by `OutboundPhiSweepWorkflow` or reported) trips K2 for the repo or channel;
- a secret in an agent diff trips K2 for the repo;
- more than 3 scope-drift events, or more than 3 `InjectionSuspected` outcomes, in an hour trip K2 for the repo;
- a Writer call outside the proxy allowlist trips K4 globally.

The spend trips of spec 8.7 are not built yet: spend over 25% of a tenant's daily budget within 60 minutes should trip
K3 for the tenant, and spend over 3 times the day's forecast should trip K1. Watch the cost dashboards until then.
The P1 pages the spec attaches to `phi.egressed` and Writer denials are alert rules (spec 7.6), outside this repo.

**Resume.** K1 can be released by OPS. K2 and above need **two distinct signed assertions, one from the APO and one
from SEC**, each with step-up: both open the switch in the portal and choose **Resume**. Assertions are kept in the
shared resume-assertion store, so the two people may use different portal replicas. When both are valid, the portal
sends `Resume` to every paused case, releases the switch and ledgers it. A resumed case re-runs its phase from its
recorded inputs.

**Drills** run monthly in staging. Also run the sandbox contract checks in
[`deploy/sandbox/README.md`](../deploy/sandbox/README.md); any `FAIL` is a P1 finding: trip K2 for the pool.

## Parking and resume

Temporal has no dead-letter queue, so failures **park** (spec 10.5). An activity that exhausts its retries, or a
non-retryable infrastructure fault, moves the case to Parked with a park reason (`FailureClassifier.ParkReasonFor`).
AutoDev then posts in the thread and in `#autodev-ops`, lists the case in the portal **Parking lot**, and escalates to
the case owner after 1 business day.

| Park reason | Typical cause | How it resumes |
|---|---|---|
| `LlmUnavailable` | The per-model breaker opened after 10 min of 429, 529 or 5xx | Automatically when the breaker closes, in jittered batches of 10% every 5 min, with gateway slow-start |
| `BudgetPaused` | The tenant's daily budget is exhausted | Automatically at tenant midnight (jittered), or after an APO-approved extension |
| `SpendLimit` | Claude returned `enforced_spend_limit_reached` (non-retryable) | An operator raises the limit, then **Re-run** from the parking lot |
| Other (`PolicyViolation`, `HashMismatch`, exhausted GitHub or sandbox retries, redaction down) | Infrastructure or a rejected changeset | Investigate with the dossier and the trace, then **Re-run**, **Re-run with overrides**, **Escalate** or **Cancel** |

Rules that keep parking safe:
- **Notifications never park.** Chat posts, card edits, Jira writes, reviewer requests, PR comments and labels set the
  `NotificationDebt` search attribute instead; `OpsSweeperWorkflow` reconciles it every 5 min. A deleted card is
  re-posted; an archived channel falls back to a direct message and the portal.
- **The PR is the point of no return.** After `OpenDraftPullRequest` succeeds the case is InReview whatever happens to
  later notifications. Cancel, HandedOff or Abandoned after that comments on the PR and labels it `autodev:stopped`.
- **Inbox rows** that fail to dispatch 10 times are parked and alerted (dispatcher metrics).
- **Paused or Parked holds nothing:** the repo lease is released and the sandbox destroyed. Resume re-checks drift,
  re-acquires the lease and rebuilds the sandbox from the base SHA plus the stored patch.

## Re-running a phase

Every phase is a function of pinned inputs (repo SHA, redacted message artifacts, content-addressed prompts, schemas and
policy), so it can be re-run (spec 4.7). The operator path is the Update `RerunPhase(phase, fromAttempt, overrides,
reason)`, sent from the portal; its validator checks the operator role and the case state. The workflow then cancels any
running child at a safe point, marks downstream artifacts `supersededBy`, writes a ledger event and re-enters the state.

| Mode | Inputs | Available |
|---|---|---|
| Retry | Same inputs and config | Portal parking lot and dossier |
| Override | New config, or human guidance (guidance for Plan or Implement first needs a G1 delta approval and passes `IngestHumanText`) | Not in the portal yet (TODO §4.7) |
| Rebase | A new `RepoPin` | Not in the portal yet (TODO §4.7) |
| Shadow | `PhaseReplayWorkflow` in namespace `autodev-replay`, with every side effect bound to fakes | Not built yet (TODO §4.2) |

A changed plan digest invalidates approvals; re-implementing the same plan does not. Re-runs get new attempt or version
IDs (`a{n}`, `v{n}`, `a{k}.r{m}`); a workflow ID is never reused.

## Replay and deploying workflow changes

**Every orchestrator change passes the replay gate** (spec 4.8):
1. In CI, `tests/AutoDev.Replay.Tests` replays the 53 golden histories. An intended change regenerates them with
   `AUTODEV_REGENERATE_HISTORIES=1 dotnet test --project tests/AutoDev.Replay.Tests`, and the diff is reviewed.
2. Before merge, in a protected GitHub Environment after CODEOWNER approval, CI calls `autodev-replay-runner` inside the
   VNet: `POST /replay {"workflowType": "CaseWorkflow", "limit": 500}`. It replays recent production histories against
   the bundled workflow assembly and returns only pass or fail, the count and the failed history IDs. CI never holds
   Temporal or codec credentials. Any `ReplayFailure` blocks the merge.

   The runner does not authenticate callers yet and replays only the assembly it was built with (TODO §4.8), so keep it
   unreachable outside the VNet (its NetworkPolicy admits only namespaces labelled `autodev.io/ci-runners`) and
   rebuild its image per orchestrator PR.

**Rollout.** Workflow hosts are Worker Deployments (`autodev-orchestrator`, `autodev-phases`) versioned by `BUILD_ID`.
Ramp a new build to 5%, then 25%, then 100% of new workflows. Keep each old version's replicas until its Pinned
workflows close (gates live under 7 days; KEDA `includeRunningWorkflowCount` keeps a draining version alive).

**Bad build:**
1. Set Current back to the last good build, so no new workflows start on the bad one.
2. Pinned phase and gate workflows already on the bad build stay there: re-run their phases in a batch with
   `RerunPhase` from recorded inputs, or apply a versioning override to the last good build when it is
   replay-compatible.
3. Withdraw gates opened on the bad build and re-open them with a new nonce.

A nondeterminism error after a deploy shows as workflow-task failures: cases stall rather than corrupt. Set Current back,
then fix forward with `Workflow.Patched`.

## Key and secret rotation

No secret lives in the repository or in a manifest. Production keys are in Key Vault (signing keys are non-exportable
Key Vault or Managed HSM keys); the workloads read them through their own workload identity.

| Secret | Where it is configured | How to rotate |
|---|---|---|
| Temporal payload codec keys (AES-256) | `AutoDev:Temporal:PayloadKeys:{id}` plus `PayloadKeyId` (workers) and `CurrentPayloadKeyId` (edge); also `AutoDev:Replay:Temporal` | Add the new key to Key Vault and to `PayloadKeys` everywhere (including the codec server and replay runner), roll the pods, then switch the current key ID and roll again. Keep the old key until every history it encrypted is past Temporal retention (at most 90 days). |
| Temporal Cloud API key | `AutoDev:Temporal:ApiKey` (from the Key Vault CSI driver) | Create a second key in Temporal Cloud, store it in Key Vault, wait for the CSI rotation poll (2 min) and roll the deployments, then revoke the old key. |
| Approval-signer, dispatcher-envelope, kill-switch and lease signing keys (ES256) | `AutoDev:ApprovalSigner:Key`, `AutoDev:Dispatcher:EnvelopeKey`, `AutoDev:Portal:KillSwitchKey`, `AutoDev:Control:LeaseSigningKeyId`; public halves in `AutoDev:Control:TrustedKeys` and `AutoDev:Policy:TrustedKeys` | Create a new key version; publish its public key with a new `KeyId` and a `NotBefore`/`NotAfter` overlap in both trusted-key lists; switch the signer's `KeyId` and `KeyUri`; retire the old public key after the longest token or envelope lifetime (envelopes: 72 h). Open gates keep their snapshotted keys, so let them close or re-open them. |
| Claude API keys, one per workspace | Key Vault `claude-api-key-{workspace}` (`AutoDev:LlmGateway:KeyVaultUri`) | Every 30 days with an overlap: create the new key, store it, let the gateway pick it up, revoke the old one. `RotateClaudeApiKey` is not built (the Admin API create endpoint is unverified), so this is a manual, ledgered runbook today. |
| Claude Admin key | `AutoDev:FinOps:AdminKeySecrets:{tenant}`, in the separate PIM-gated vault | Manual through PIM; every use is ledgered. |
| GitHub App private keys (Writer, reader, Governor) | `...:App:SigningKeyId` (Key Vault key; Key Vault signs the RS256 JWT) | Generate a new key in the GitHub App, import it as a new Key Vault key version, switch `SigningKeyId`, then delete the old key in GitHub. |
| Sandbox run-token key | Key Vault secret `sandbox-run-token-key` (controller) and `AutoDev:Agents:RunTokenKeyBase64` (runners, from the CSI driver) | Both sides must change together: during rotation runners may hold the old key, and overlap acceptance is not built (TODO §3.1), so rotate in a quiet window or with K3 engaged. |
| Slack, Teams, Jira, GitHub webhook secrets | Key Vault secret URIs in `AutoDev:Slack`, `AutoDev:Chat`, `AutoDev:Jira`, `AutoDev:Ingress` | Rotate in the vendor console, store the new value as a new secret version; the services read the latest version. |
| mTLS certificates (runners, sandboxd) | cert-manager issuers; `AutoDev:Agents:ClientCertificatePemPath`, `AutoDev:Sandbox:*CaPath` | Issued short-lived by cert-manager. Certificate reload is not built in `sandboxd` (TODO §3.2); pods live at most 2 h. |

## Routine signals and sweeps

| What | When | Watch for |
|---|---|---|
| `OpsSweeperWorkflow` | Every 5 min; hourly `AnchorLedger`, daily `VerifyLedgerChain` | Stalls by `State` and `StateEnteredAt`; `NotificationDebt`; a chain mismatch is a P1 |
| `SyntheticProbeWorkflow` | Every 30 min through Slack and Teams | Probe failures (WAF blocks, auth). The probe activity is not built yet (TODO §7.6) |
| `OutboundPhiSweepWorkflow` | Nightly | A hit opens an incident and trips K2 |
| `CostReconciliationWorkflow` | Daily per tenant (`autodev.finops`) | Drift above 5% between the ledger and the Claude cost report |
| `RetentionWorkflow` | Daily | `autodev/*` branches with no PR; branches with no open PR after 30 days for owner-approved cleanup |
| `OutcomeSweepWorkflow` | Daily for 14 days per case | Reverts of AutoDev PRs (the revert watch is not built yet, TODO §4.2) |

Health endpoints are `/healthz` (liveness) and `/readyz` (readiness, including Temporal). Dashboards and SLOs follow
spec Sections 7.5 and 7.6.

## Disaster recovery

- **Targets:** RPO 15 min, RTO 4 h.
- **Replication:** Blob RA-GRS; a PostgreSQL geo-replica (it holds no message text); replicated Managed HSM; a
  multi-region Temporal Cloud namespace (verify the SLA and BAA before build).
- **Inference failover:** after the breaker has been open for 30 min, OPS (with SEC approval) fails over to Claude in
  Microsoft Foundry at attempt boundaries only. In-flight agent runs restart from their hand-off notes. Foundry
  eligibility under the BAA is unverified.
- **Drills:** the region failover runbook runs quarterly in staging.
