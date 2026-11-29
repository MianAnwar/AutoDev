# Security

How AutoDev keeps humans in control and data contained (spec Sections 3.2, 4.6, 6.4, 7.7, 8 and 9). For the threat model
and the SOC 2 and HIPAA mapping, see spec Sections 9.1 and 9.5.

- [Principles](#principles)
- [Approvals](#approvals)
- [Actor tokens and the dec claim](#actor-tokens-and-the-dec-claim)
- [Signed envelopes for signals and messages](#signed-envelopes-for-signals-and-messages)
- [PHI, PII and secrets](#phi-pii-and-secrets)
- [Sandbox isolation](#sandbox-isolation)
- [GitHub write path](#github-write-path)
- [Identities and secrets](#identities-and-secrets)
- [Known gaps](#known-gaps)

## Principles

- **A human approves before any code is written, and humans merge.** AutoDev opens draft PRs only, from a bot-org fork.
- **The workflow decides, models do not.** No model or agent chooses the next phase, calls another agent, talks to a
  person or acts irreversibly.
- **Every state change is authenticated inside the workflow.** Updates carry signed actor tokens checked by synchronous
  validators, so a rejected request never reaches history. State-changing signals carry signed envelopes.
- **Fail closed.** Redaction, DLP, policy evaluation, token verification and missing Production settings all stop the
  work rather than fall back.

## Approvals

The G1 plan approval (spec 2.3 row 23, 4.6, 8.4) is a `HumanGateWorkflow` (Pinned, ID `case/{caseId}/gate/{n}`).

1. **Snapshot at open.** One activity snapshots the eligible approvers (CODEOWNERS of the scoped paths intersected with
   `grp-autodev-approvers-<team>`) and their roles, the risk tier, the required roles, step-up (always at High), the
   reminder ladder, the policy version and the trusted public keys. Later validation is then deterministic.
2. **The card binds the plan.** Its buttons carry `GateCardAction{caseId, gateId, planVersion, planSha256, nonce,
   decision, option}`. The plan digest covers the expanded file list, the declared new files and the base SHA.
3. **The click is re-verified.** Ingress verifies the Slack HMAC (v0, constant-time, 5-minute window) or the Bot
   Connector JWT, then sends the raw signed request to `autodev-approval-signer`. The signer verifies it again itself,
   resolves the clicker to an Entra object ID, checks live group membership, and mints a `VerifiedActor` token that
   embeds the request hash and the card copy (channel and message) that was clicked. Five rejections in 10 minutes from
   one identity raise a P2 alert.
4. **The Update is validated.** The dispatcher sends Update `SubmitDecision` with ID `{gateId}:{oid}:{nonce}`. The
   validator checks that the gate is open, the token verifies against the snapshot keys and is unexpired, the actor is
   in the snapshot with a required role, separation of duties holds (no requester self-approval outside docs-only and
   tests-only classes), the actor has not voted, the digest and nonce are current, the step-up claim is present when
   required, the clicked card copy is one recorded in `gate.cards[]` (a forwarded copy is refused), and the token's `dec`
   claim equals the decision.
5. **Quorum** is counted by distinct people per role slot. A ScopeChange gate keeps at least one prior approver when
   still eligible.

High-tier approvals, kill-switch resume and break-glass go through the portal with Entra Conditional Access step-up (MFA
within 10 minutes, compliant device); the portal shows the plan digest in a confirmation step. An approval expires after
7 days (Low and Medium) or 3 days (High), and drift on scoped files withdraws the gate.

## Actor tokens and the dec claim

`VerifiedActor` tokens (`AutoDev.Contracts.Security`) are compact ES256 tokens:
- **Minted only by `autodev-approval-signer`**, with a non-exportable Managed HSM key that no other identity can use. A
  compromised dispatcher or Temporal operator cannot forge an approval.
- **Valid at most 5 minutes**, with `iat` skew tolerated, and bound to the action (`gate.decide`, `case.resume`,
  `case.rerun`, ...), the target (`gateId` plus `nonce`), the actor's Entra object ID and roles, the hash of the raw
  request, and step-up claims (`auth_time`, `acrs`, `amr`) for portal tokens.
- **`dec` binds the decision** (integration decision C11): a `gate.decide` token carries `dec` = `Approve`, `Reject`,
  `RequestChanges` or `Answer`, and `HumanGateWorkflow` rejects a decision that differs. Without it, a valid token for a
  Reject click could be replayed as an Approve.
- **Verified against a key of the right purpose.** Each `TrustedKey` has a `KeyPurpose` (`ActorToken`,
  `SignalEnvelope`, `KillSwitch`, `LeaseSignal`) and a validity window; a key verifies only its own purpose. Workflows
  load trusted keys through the `GetTrustedKeys` activity, never from start input the dispatcher writes.
- **Short-lived storage.** A minted token waits in the inbox row's `actor_token` column only until dispatch and is purged
  by TTL; it never sits in routing JSON. Database grants should limit who can read that column.

## Signed envelopes for signals and messages

Signals cannot be rejected synchronously, so every state-changing signal (`PrEvent`, `CiEvent`, `RepoLeaseGranted`,
`LeaseLost`, `Pause`) and every `RegisterMessage` Update carries a signed envelope (`SignalEnvelopes`, at most 72 h):
- the dispatcher signs webhook-derived messages with its envelope key;
- an activity on `autodev.integrations` signs repo-coordinator grants and losses with the lease key;
- the portal's kill-switch tooling signs the batch `Pause`.

Unsigned or wrongly signed signals are dropped and logged as security events. The first `RegisterMessage` arrives
before the case has loaded its keys, so it is buffered and verified right after `GetTrustedKeys`; an unverifiable first
message closes the case silently. `Nudge` is the only unsigned signal: a hint that never changes state.

## PHI, PII and secrets

- **Every human-supplied text passes `IngestHumanText`** (`StoreRawMessage`, `RedactAndScan`, `content-safety-screen`)
  before it becomes an artifact or reaches a model: the first message, clarification answers, gate comments and
  reasons, operator guidance and PR review threads. The dispatcher passes only inbox refs.
- **Raw bodies go straight to Blob `restricted`** (envelope-encrypted with the restricted CMK). PostgreSQL inbox rows
  hold metadata only, so no message text reaches the database, its replica or its backups.
- **Redaction fails closed.** A detector failure parks the case. PHI inside a forwarded or pasted block keeps the whole
  block in `restricted`, and models get only a structural description. PHI found triggers a private notice to the
  reporter and a privacy ticket; a secret found triggers a SEC rotation ticket.
- **Outbound DLP** (`ScanOutbound`) runs before every chat, Jira and GitHub write; a hit parks the case for privacy
  review. Model text is escaped per channel, and links are built by code from the portal-host allowlist.
  `OutboundPhiSweepWorkflow` re-scans posted content nightly; a hit opens an incident and trips K2.
- **Where data may live** (spec 9.4): PHI only in `restricted` (30 days); never in prompts, logs, traces, Temporal,
  PostgreSQL, chat replies, GitHub or Jira. Clinician and candidate PII appear only as tokens (`[PERSON_1]`) in clean
  artifacts.
- **Telemetry is metadata only** (spec 7.7): no message text, prompts, completions, code or PHI. Exceptions export as
  type plus `autodev.error_code`. The Anthropic SDK's telemetry content mode is set to metadata-only in code, start-up
  fails if any `ANTHROPIC_OPEN_TELEMETRY*` variable is set, and `deploy/tools/check-manifests.py` fails CI if a manifest
  sets one. The OpenTelemetry Collector's redaction processor is a second net.
- **Temporal never sees PHI.** Payloads are records of artifact references, under 256 KB, encrypted by the AES-256-GCM
  payload codec with keys from Key Vault.
- **Claude** runs in a HIPAA-ready organization under a BAA with GA features only. Full redacted prompts and responses
  are kept in `restricted` (`llm.exchange`, `agent.transcript`), readable only through PIM just-in-time access.

## Sandbox isolation

Every agent tool call, build and test runs in a single-use sandbox pod (spec 3.2 Z4, 9.1). The details and the contract
checks are in [`deploy/sandbox/README.md`](../deploy/sandbox/README.md). In short:
- **A VM per pod** (AKS Pod Sandboxing, `kata-vm-isolation`) on a tainted node pool.
- **No credentials:** no service-account token, no repo token (the repo arrives as a git bundle built by
  `repo-fetcher`), no service links; the per-run token never enters the pod (only its hash).
- **Least privilege:** non-root, read-only root filesystem, all capabilities dropped, RuntimeDefault seccomp, writable
  `emptyDir` volumes with size limits, CPU and memory limits, at most 2 h (`activeDeadlineSeconds`), destroyed after one
  run, reaped 15 minutes after expiry.
- **Network:** deny-all; the NuGet mirror only during controller-side restore (and for approved new dependencies), with
  DNS limited to the mirror's name; ingress only from the controller and the leasing runner.
- **Every `sandboxd` call is checked:** the caller's mTLS identity (URI SAN), the per-run token bound to the sandbox,
  run and attempt (older attempts are refused), and the workspace mode (read-only for explore agents, `tests/**` for the
  Reproducer, the approved scope plus tests for the Implementer, build and test only for verification).
- **Tool confinement:** relative paths only, no `..` or `.git`, symlinks resolved hop by hop, argv-only commands from an
  allowlist with a clean environment, timeouts and output caps; git runs without system config, hooks or
  `.gitattributes` drivers.
- **Verification keeps the base build infrastructure:** protected build, test and CI paths are restored from the base
  SHA before the build, so a changeset cannot weaken its own checks.

## GitHub write path

- The Writer App holds Contents write only on the bot-org forks (`ssi-autodev/{repo}`), Pull requests write on the
  target repos, and no Workflows, Administration, Actions, Secrets or Environments permission. It is never a ruleset
  bypass actor.
- It reaches GitHub only through `autodev-github-proxy`, whose allowlist denies merge, ready-for-review, releases,
  dispatches, ref deletes and GraphQL mutations. A NetworkPolicy blocks every other egress from
  `autodev-github-writer`. Any Writer event outside the allowlist pages P1 and trips K4.
- Commits are created through the Git Data API so GitHub signs them, with `AutoDev-Case`, `AutoDev-Plan`,
  `AutoDev-Requested-By`, `AutoDev-Approved-By` and `AutoDev-Agent` trailers. PRs carry a deterministic provenance
  block rendered by code (`RenderProvenance`); the model never authors provenance.
- CI runs the cross-repo PR without secrets or a write token, after a maintainer approves the run. The Governor App
  posts the required `autodev/governance` check.

## Identities and secrets

- **One Entra workload identity per pool** (`deploy/`), each able to read only its own Key Vault secrets and keys.
  `AutoDev.Hosts.Workers` refuses to start when a role is handed another role's settings (`RoleSettingsGuard`), and
  workers refuse `ANTHROPIC_API_KEY`: only `autodev-llm-gateway` holds a Claude key, and only `autodev-finops` holds the
  Admin key (in a separate PIM-gated vault).
- **No secrets in code, configuration or manifests.** Production reads secrets from Key Vault by URI at run time; the
  few that are plain settings (Temporal API key and payload keys, webhook and signing secrets, the run-token key) reach
  the pod through the Key Vault CSI driver. Local runs use generated keys or user-secrets.
- **Signing keys are non-exportable** Key Vault or Managed HSM keys; services call sign operations and never see the
  key. Rotation is in [operations.md](operations.md#key-and-secret-rotation).
- **The ledger** (`ledger_events`) is a per-tenant hash chain written under an advisory lock by an INSERT-only role,
  anchored hourly to WORM storage and checked daily. It records every decision, side effect, tool call (hashes), policy
  evaluation and PIM read of `restricted`, with human text as refs and hashes only.

## Known gaps

These are tracked in [backlog.md](backlog.md); the main ones before production:
- the per-case portal ACL (§3.1);
- mTLS between control-plane services (service mesh), with managed-identity tokens as today's caller check (§3.2);
- the App Configuration kill-switch flag read by every gateway, and the K3 batch-cancel (§8.7);
- the Governor's spec 8.4 rules (governed PRs fail the check until then) (§8.4);
- the Presidio and Azure Language PII containers alongside the in-process detector (§3.1);
- `autodev-github-proxy` and the codec server have no project yet (§3.1);
- vendor confirmations marked VERIFY, such as Workload Identity Federation to the Claude API and Teams token issuers.
