# Backlog

Every deferred item in the code is marked `TODO(spec §x.y): <what>` (not built yet; production paths throw or are
gated off) or `VERIFY(spec §x.y): <what to check>` (an assumption to confirm before production, with the
conservative fallback in place). This page lists them all, grouped by spec section.

Do not edit it by hand. Regenerate it from the `AutoDev` folder:

```bash
python3 docs/tools/make-backlog.py
```

**156 markers: 105 TODO and 51 VERIFY.**

## Counts by spec section

| Spec section | TODO | VERIFY |
|---|---:|---:|
| §2 | 2 | 4 |
| §3 | 19 | 17 |
| §4 | 15 | 1 |
| §5 | 12 | 0 |
| §6 | 10 | 0 |
| §7 | 4 | 2 |
| §8 | 24 | 7 |
| §9 | 5 | 4 |
| §10 | 10 | 2 |
| §11 | 4 | 14 |
| **Total** | **105** | **51** |

## Counts by project

| Project or folder | TODO | VERIFY |
|---|---:|---:|
| `aspire/AutoDev.AppHost` | 1 | 0 |
| `deploy/base` | 17 | 2 |
| `deploy/sandbox` | 2 | 4 |
| `src/AutoDev.Activities.FinOps` | 3 | 1 |
| `src/AutoDev.Activities.GitHubWriter` | 1 | 0 |
| `src/AutoDev.Activities.Integrations` | 17 | 10 |
| `src/AutoDev.Activities.LlmSteps` | 3 | 2 |
| `src/AutoDev.Agents` | 2 | 1 |
| `src/AutoDev.ApprovalSigner` | 1 | 0 |
| `src/AutoDev.Contracts` | 7 | 1 |
| `src/AutoDev.Data` | 2 | 0 |
| `src/AutoDev.Dispatcher` | 6 | 0 |
| `src/AutoDev.Edge.Security` | 4 | 8 |
| `src/AutoDev.GitHubApps` | 1 | 1 |
| `src/AutoDev.Governor` | 3 | 1 |
| `src/AutoDev.Hosts.Workers` | 1 | 2 |
| `src/AutoDev.Ingress` | 3 | 1 |
| `src/AutoDev.LlmGateway` | 3 | 1 |
| `src/AutoDev.Observability` | 0 | 2 |
| `src/AutoDev.Policy` | 4 | 0 |
| `src/AutoDev.Portal` | 5 | 3 |
| `src/AutoDev.ReplayRunner` | 2 | 0 |
| `src/AutoDev.Sandbox.Controller` | 4 | 6 |
| `src/AutoDev.Sandbox.Daemon` | 3 | 3 |
| `src/AutoDev.Workflows` | 8 | 0 |
| `tests/AutoDev.Evals` | 2 | 0 |
| `tests/AutoDev.Workflows.Tests` | 0 | 2 |

## §2 Placement map: where the workflow lives and where agents run

### §2.3 Placement table (2 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.Integrations/WorkContext/WorkContextActivities.cs:68`](../src/AutoDev.Activities.Integrations/WorkContext/WorkContextActivities.cs#L68) | open AutoDev cases join the candidates once briefs are indexed for search. |
| TODO (row 30) | [`src/AutoDev.Contracts/Activities/IWorkContextActivities.cs:41`](../src/AutoDev.Contracts/Activities/IWorkContextActivities.cs#L41) | G2 builds ci.summary with the read-only GitHub reader |

### §2.4 What lives where (0 TODO, 4 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY | [`src/AutoDev.Activities.Integrations/Chat/ChatErrors.cs:35`](../src/AutoDev.Activities.Integrations/Chat/ChatErrors.cs#L35) | the Bot Connector's error bodies for archived teams, removed bots and deleted activities; until confirmed, 403 maps to NotInChannel when the bot was removed and 404 to MessageNotFound on edits. |
| VERIFY | [`src/AutoDev.Activities.Integrations/Chat/TeamsChannel.cs:27`](../src/AutoDev.Activities.Integrations/Chat/TeamsChannel.cs#L27) | proactive thread replies with this conversation ID form on Microsoft.Teams.Core 2.2.1. |
| VERIFY | [`src/AutoDev.Activities.Integrations/Chat/TeamsChannel.cs:41`](../src/AutoDev.Activities.Integrations/Chat/TeamsChannel.cs#L41) | a proactive 1:1 is the private-notice form; a refresh.userIds user-specific view is the fallback. |
| VERIFY | [`src/AutoDev.Ingress/Teams/TeamsEndpoint.cs:21`](../src/AutoDev.Ingress/Teams/TeamsEndpoint.cs#L21) | the Action.Execute response shape (message versus a refreshed card) and the invoke deadline. |

## §3 System architecture

### §3.1 Components (16 TODO, 7 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`deploy/base/codec-server.yaml:2`](../deploy/base/codec-server.yaml#L2) | no project builds this image yet. |
| TODO | [`deploy/base/github-proxy.yaml:3`](../deploy/base/github-proxy.yaml#L3) | no project builds this image yet (YARP with a route allowlist); until it exists the Writer has no route to GitHub. |
| TODO | [`deploy/base/sandbox-controller.yaml:199`](../deploy/base/sandbox-controller.yaml#L199) | per-replica bundle cache; a shared, blob-backed cache would survive restarts and replicas. |
| TODO | [`deploy/base/verify-runner.yaml:194`](../deploy/base/verify-runner.yaml#L194) | per-replica bundle cache; a shared, blob-backed cache would survive restarts and replicas. |
| TODO | [`src/AutoDev.Activities.FinOps/FinOpsActivities.cs:81`](../src/AutoDev.Activities.FinOps/FinOpsActivities.cs#L81) | creating and revoking workspace API keys through the Admin API is unverified (no documented create endpoint was confirmed); rotation stays a manual, ledgered runbook until it is. |
| TODO | [`src/AutoDev.Activities.FinOps/FinOpsActivities.cs:84`](../src/AutoDev.Activities.FinOps/FinOpsActivities.cs#L84) | Admin API key rotation is unverified |
| TODO | [`src/AutoDev.Activities.Integrations/Ingest/SensitiveDataDetector.cs:12`](../src/AutoDev.Activities.Integrations/Ingest/SensitiveDataDetector.cs#L12) | add the Presidio and Azure Language PII containers (names without context, licenses, DEA, Bullhorn and SSI Secondary IDs) and gitleaks as sidecars; these rules stay as the always-on floor and the recall gate's baseline. |
| TODO | [`src/AutoDev.Activities.Integrations/IntegrationsServiceCollectionExtensions.cs:152`](../src/AutoDev.Activities.Integrations/IntegrationsServiceCollectionExtensions.cs#L152) | the integration phase registers Microsoft.Teams.Core's ConversationClient with Bot Connector authentication (single-tenant bot, managed identity) in the worker host. |
| TODO | [`src/AutoDev.Dispatcher/Relay/OutboxRelayService.cs:17`](../src/AutoDev.Dispatcher/Relay/OutboxRelayService.cs#L17) | the analytics sink is not named in the spec; Production registers no publisher and no relay until it is. |
| TODO | [`src/AutoDev.Edge.Security/Temporal/TemporalClientRegistration.cs:42`](../src/AutoDev.Edge.Security/Temporal/TemporalClientRegistration.cs#L42) | mTLS client certificates for Temporal Cloud are not wired; the API key is the only credential built. |
| TODO | [`src/AutoDev.Edge.Security/Verification/PortalIdentityOptions.cs:23`](../src/AutoDev.Edge.Security/Verification/PortalIdentityOptions.cs#L23) | replace with a managed-identity client assertion (federated credential) so no secret exists. |
| TODO | [`src/AutoDev.Hosts.Workers/WorkerRoles.cs:75`](../src/AutoDev.Hosts.Workers/WorkerRoles.cs#L75) | repo-fetcher is meant to be its own deployment, the only one with GitHub egress and the contents: read token; the controller library runs the fetcher in process, so this role holds both today. |
| TODO | [`src/AutoDev.Portal/Security/CaseAccess.cs:12`](../src/AutoDev.Portal/Security/CaseAccess.cs#L12) | the per-case ACL for other cases (requester, channel members at intake, CODEOWNERS, platform roles) is not applied; every signed-in user still sees cases that are not security-sensitive. |
| TODO | [`src/AutoDev.Portal/Security/CaseAccessGuard.cs:36`](../src/AutoDev.Portal/Security/CaseAccessGuard.cs#L36) | the CODEOWNERS of the case's scope (GateSpec.CodeownerOids) are in neither GateView nor CaseStatus, so the portal cannot pass them yet; until it can, only SEC sees a security-sensitive case. |
| TODO | [`src/AutoDev.Sandbox.Controller/Client/KeyVaultRunTokenKeyProvider.cs:23`](../src/AutoDev.Sandbox.Controller/Client/KeyVaultRunTokenKeyProvider.cs#L23) | key rotation overlap: during a rotation a runner may still hold the previous key; accept both. |
| TODO | [`src/AutoDev.Sandbox.Controller/Repos/BundleCache.cs:15`](../src/AutoDev.Sandbox.Controller/Repos/BundleCache.cs#L15) | the cache is per replica (a persistent volume); a shared, blob-backed cache would avoid rebuilding a bundle when PinRepo and AcquireSandbox land on different repo-fetcher replicas. |
| VERIFY | [`deploy/sandbox/cilium-mirror-egress.yaml:6`](../deploy/sandbox/cilium-mirror-egress.yaml#L6) | ACNS FQDN filtering on the AKS version in use (CiliumNetworkPolicy toFQDNs plus the DNS proxy). |
| VERIFY | [`src/AutoDev.Activities.Integrations/Jira/JiraAuthHandler.cs:26`](../src/AutoDev.Activities.Integrations/Jira/JiraAuthHandler.cs#L26) | Jira Cloud accepts Entra-issued tokens only through an Atlassian Guard or OAuth federation; the conservative default is ApiToken. |
| VERIFY | [`src/AutoDev.Activities.Integrations/Jira/JiraRestClient.cs:89`](../src/AutoDev.Activities.Integrations/Jira/JiraRestClient.cs#L89) | /rest/api/3/search/jql (enhanced search) replaces the deprecated /rest/api/3/search on Jira Cloud. |
| VERIFY | [`src/AutoDev.Agents/Sandbox/MtlsHandler.cs:8`](../src/AutoDev.Agents/Sandbox/MtlsHandler.cs#L8) | the client certificate comes from the agent-runner pod identity; until the issuance path is confirmed it is loaded from the PEM files named in AutoDev:Agents. |
| VERIFY | [`src/AutoDev.Edge.Security/Verification/TeamsOptions.cs:25`](../src/AutoDev.Edge.Security/Verification/TeamsOptions.cs#L25) | a single-tenant Azure Bot (managed identity) may receive tokens issued by https://sts.windows.net/{tenantId}/ or https://login.microsoftonline.com/{tenantId}/v2.0; add them here once confirmed. |
| VERIFY | [`src/AutoDev.Hosts.Workers/WorkerHost.cs:126`](../src/AutoDev.Hosts.Workers/WorkerHost.cs#L126) | Microsoft.Teams.Apps 2.2.1 acquires Bot Connector tokens with the user-assigned managed identity when the section has no ClientCredentials; check it against a single-tenant Azure Bot before the pilot. |
| VERIFY | [`src/AutoDev.Sandbox.Controller/Provisioning/KubernetesSandboxProvisioner.cs:54`](../src/AutoDev.Sandbox.Controller/Provisioning/KubernetesSandboxProvisioner.cs#L54) | pods/exec stdin streaming on KubernetesClient 21 (protocol v5); sandboxd re-checks the SHA-256. |

### §3.2 Trust boundaries (3 TODO, 9 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.ApprovalSigner/ApprovalSignerApp.cs:73`](../src/AutoDev.ApprovalSigner/ApprovalSignerApp.cs#L73) | mTLS between edge pods (service mesh) is not set up; managed-identity tokens are the caller check. |
| TODO | [`src/AutoDev.Edge.Security/Signer/ApprovalSignerClient.cs:20`](../src/AutoDev.Edge.Security/Signer/ApprovalSignerClient.cs#L20) | the mTLS alternative (service mesh identity) is not set up; managed-identity tokens are the only path built. |
| TODO | [`src/AutoDev.Sandbox.Daemon/SandboxdApp.cs:88`](../src/AutoDev.Sandbox.Daemon/SandboxdApp.cs#L88) | reload the certificate when the issuer rotates it; pods live at most 2 h, so certificates are issued for longer than a pod's lifetime until then. |
| VERIFY | [`deploy/base/agent-runner-explore.yaml:121`](../deploy/base/agent-runner-explore.yaml#L121) | .NET on Linux honours SSL_CERT_FILE for X509 chain building; replace this with a server CA setting in AutoDev:Agents when one exists. |
| VERIFY | [`deploy/base/agent-runner-implement.yaml:120`](../deploy/base/agent-runner-implement.yaml#L120) | .NET on Linux honours SSL_CERT_FILE for X509 chain building; replace this with a server CA setting in AutoDev:Agents when one exists. |
| VERIFY | [`deploy/sandbox/pod-template.yaml:77`](../deploy/sandbox/pod-template.yaml#L77) | issuer, URI SAN format and a lifetime longer than the 2 h pod maximum. |
| VERIFY | [`src/AutoDev.Hosts.Workers/AttemptApiListener.cs:74`](../src/AutoDev.Hosts.Workers/AttemptApiListener.cs#L74) | revocation for short-lived workload certificates (none by default for the mesh CA), as in AttemptApiAuthorizer. |
| VERIFY | [`src/AutoDev.Sandbox.Controller/Attempts/AttemptApiAuthorizer.cs:83`](../src/AutoDev.Sandbox.Controller/Attempts/AttemptApiAuthorizer.cs#L83) | revocation for short-lived workload certificates (none by default for the mesh CA). |
| VERIFY | [`src/AutoDev.Sandbox.Controller/Client/SandboxdConnector.cs:62`](../src/AutoDev.Sandbox.Controller/Client/SandboxdConnector.cs#L62) | pods are reached by IP, so the host name is not checked; the chain must lead to the sandbox CA. Pin the per-pod URI SAN once the issuer's SAN format is settled. |
| VERIFY | [`src/AutoDev.Sandbox.Controller/Provisioning/SandboxPodBuilder.cs:117`](../src/AutoDev.Sandbox.Controller/Provisioning/SandboxPodBuilder.cs#L117) | the cert-manager CSI driver attributes for per-pod server certificates (URI SAN, lifetime > 2 h). |
| VERIFY | [`src/AutoDev.Sandbox.Daemon/SandboxdApp.cs:105`](../src/AutoDev.Sandbox.Daemon/SandboxdApp.cs#L105) | revocation for short-lived workload certificates (none by default for the mesh CA). |
| VERIFY | [`src/AutoDev.Sandbox.Daemon/Security/CallerIdentity.cs:31`](../src/AutoDev.Sandbox.Daemon/Security/CallerIdentity.cs#L31) | the workload identity format (SPIFFE-style URI SANs from the mesh or cert-manager CSI driver). |

### §3.4 Key decisions (decision; rejected alternative in one line) (0 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY (D11) | [`src/AutoDev.Sandbox.Controller/Repos/GitHubRepoRemote.cs:43`](../src/AutoDev.Sandbox.Controller/Repos/GitHubRepoRemote.cs#L43) | the Writer App's installation on the target org grants contents: read. |

## §4 Workflow decomposition and case state machine

### §4.2 Workflow catalog (3 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs:139`](../src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs#L139) | the 14-day revert watch needs merged-PR and revert-commit reads per tenant; not built yet. |
| TODO | [`src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs:141`](../src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs#L141) | outcome revert watch |
| TODO | [`src/AutoDev.Workflows/WorkflowSets.cs:13`](../src/AutoDev.Workflows/WorkflowSets.cs#L13) | PhaseReplayWorkflow and EvalSuiteWorkflow run in other namespaces and are not built yet. |

### §4.4 Transition table (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Workflows/Cases/CaseWorkflow.Gates.cs:110`](../src/AutoDev.Workflows/Cases/CaseWorkflow.Gates.cs#L110) | re-run duplicate-judge on report.CandidatesRef and route a likely duplicate back to the requester. |

### §4.5 Loop bounds (0 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY | [`src/AutoDev.Contracts/Catalog/AgentCatalog.cs:51`](../src/AutoDev.Contracts/Catalog/AgentCatalog.cs#L51) | xhigh needs the C# Effort enum to expose it; the fallback for attempt 3 is High. |

### §4.6 Human waits that last days (5 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`aspire/AutoDev.AppHost/AutoDevResourceExtensions.cs:67`](../aspire/AutoDev.AppHost/AutoDevResourceExtensions.cs#L67) | G2's GetTrustedKeys could read AutoDev:LocalKeys directly (C15 worker side), making this mapping redundant. |
| TODO | [`src/AutoDev.Activities.Integrations/GitHub/OctokitGitHubReader.cs:25`](../src/AutoDev.Activities.Integrations/GitHub/OctokitGitHubReader.cs#L25) | compare lists at most 300 files; beyond that, page the commits and union their files. |
| TODO | [`src/AutoDev.Policy/Directory/ConfiguredTrustedKeyProvider.cs:7`](../src/AutoDev.Policy/Directory/ConfiguredTrustedKeyProvider.cs#L7) | read the keys from the same Key Vault source as GetTrustedKeys so rotation needs no config change. |
| TODO | [`src/AutoDev.Portal/Actions/TrustedKeySources.cs:40`](../src/AutoDev.Portal/Actions/TrustedKeySources.cs#L40) | read actor-token keys from the trusted-key store used by GetTrustedKeys |
| TODO | [`src/AutoDev.Workflows/Cases/CaseWorkflow.Phases.cs:90`](../src/AutoDev.Workflows/Cases/CaseWorkflow.Phases.cs#L90) | a changed policy version should re-evaluate the plan's risk; it is logged only for now. |

### §4.7 Re-running a phase from its artifacts (3 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.LlmSteps/Config/ConfigBundle.cs:20`](../src/AutoDev.Activities.LlmSteps/Config/ConfigBundle.cs#L20) | resolve "pinned" from the release LlmStepInput.ConfigSnapshot names once workers hold several releases (canaries, Section 8.10); a worker loads one release today. |
| TODO | [`src/AutoDev.Portal/Actions/PortalCommands.cs:141`](../src/AutoDev.Portal/Actions/PortalCommands.cs#L141) | Override (new config or guidance) and Rebase (new pin) modes need artifact pickers; only Retry is offered. |
| TODO | [`src/AutoDev.Workflows/Cases/CaseRules.cs:45`](../src/AutoDev.Workflows/Cases/CaseRules.cs#L45) | guidance for Plan or Implement first needs a G1 delta approval that shows the guidance; until that gate exists, such overrides are rejected rather than applied without approval. |

### §4.8 Workflow versioning (3 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`deploy/base/replay-runner.yaml:3`](../deploy/base/replay-runner.yaml#L3) | it does not authenticate callers yet, so only the CI runner namespace may reach it. |
| TODO | [`src/AutoDev.ReplayRunner/Program.cs:18`](../src/AutoDev.ReplayRunner/Program.cs#L18) | authenticate the CI caller (workload identity from the protected GitHub Environment) before replaying. |
| TODO | [`src/AutoDev.ReplayRunner/Program.cs:23`](../src/AutoDev.ReplayRunner/Program.cs#L23) | accept the CI-built workflow assembly (signed, hash-pinned, loaded into an isolated context) instead of only the bundled one; until then the runner image is rebuilt per orchestrator PR. |

## §5 Agent catalog

### §5.2 LLM steps (one call each, no tools) (4 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.Integrations/GitHub/OctokitGitHubReader.cs:111`](../src/AutoDev.Activities.Integrations/GitHub/OctokitGitHubReader.cs#L111) | a truncated tree (over 100,000 entries) needs a walk by subtree; it fails closed until then. |
| TODO | [`src/AutoDev.Activities.Integrations/GitHub/OctokitGitHubReader.cs:112`](../src/AutoDev.Activities.Integrations/GitHub/OctokitGitHubReader.cs#L112) | the recursive tree was truncated |
| TODO | [`src/AutoDev.Activities.LlmSteps/Steps/StepOutputProcessor.cs:77`](../src/AutoDev.Activities.LlmSteps/Steps/StepOutputProcessor.cs#L77) | expand scope globs at the pinned SHA into an explicit file list (needs the sandbox repo map). |
| TODO | [`src/AutoDev.Contracts/Activities/IArtifactFactsActivities.cs:13`](../src/AutoDev.Contracts/Activities/IArtifactFactsActivities.cs#L13) | G2 implements and registers it on autodev.integrations (moved from G1 in phase 3). Until then Intake, Planning, Verification and CI triage cannot run in production. |

### §5.3 Agents (bounded tool loops in one heartbeating activity each) (4 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Agents/Tools/ToolNames.cs:13`](../src/AutoDev.Agents/Tools/ToolNames.cs#L13) | query_logs (approved KQL templates over sanitized tables), enabled per service after Privacy sign-off. |
| TODO | [`src/AutoDev.Policy/Activities/PolicyActivities.cs:315`](../src/AutoDev.Policy/Activities/PolicyActivities.cs#L315) | match each changed code or response to its own contractChanges entry; any listed change covers every edit today. |
| TODO | [`src/AutoDev.Sandbox.Daemon/Execution/ToolRunner.cs:82`](../src/AutoDev.Sandbox.Daemon/Execution/ToolRunner.cs#L82) | Microsoft.Testing.Platform projects take --report-trx instead of the VSTest logger. |
| TODO | [`src/AutoDev.Workflows/Phases/ImplementationWorkflow.cs:22`](../src/AutoDev.Workflows/Phases/ImplementationWorkflow.cs#L22) | take the repo's test globs from the routing decision once it carries them; until then sandboxd denies test writes outside these globs, which fails closed. |

### §5.4 Harness loop and Policy Enforcement Point (3 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Sandbox.Controller/Lifecycle/SandboxLifecycle.cs:137`](../src/AutoDev.Sandbox.Controller/Lifecycle/SandboxLifecycle.cs#L137) | the check and the rebuild are atomic per controller process only; replicas rely on Temporal running one attempt at a time (heartbeat timeout) and on sandboxd rejecting older attempts. |
| TODO | [`src/AutoDev.Sandbox.Controller/Lifecycle/SandboxLifecycle.cs:221`](../src/AutoDev.Sandbox.Controller/Lifecycle/SandboxLifecycle.cs#L221) | drop this fallback once the harness (G3) references the patch as agent.workspace_patch. |
| TODO | [`src/AutoDev.Workflows/Phases/ImplementationWorkflow.cs:69`](../src/AutoDev.Workflows/Phases/ImplementationWorkflow.cs#L69) | an attempt that ends Incomplete loses its unextracted work; starting the next one from its last agent.workspace_patch needs AgentRunResult to carry that ref (contract request). |

### §5.6 Fallback tool profile B (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Agents/AgentsServiceCollectionExtensions.cs:34`](../src/AutoDev.Agents/AgentsServiceCollectionExtensions.cs#L34) | tool profile B (text editor plus bash with the argv grammar) if the Section 9.3 test rejects strict tools. |

## §6 Artifact model

### §6.1 Artifact types (2 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.Integrations/WorkContext/WorkContextActivities.cs:132`](../src/AutoDev.Activities.Integrations/WorkContext/WorkContextActivities.cs#L132) | "unresolved" needs the GraphQL reviewThreads.isResolved field; REST review comments since the last push are used. |
| TODO | [`src/AutoDev.Sandbox.Daemon/Services/SandboxdService.cs:191`](../src/AutoDev.Sandbox.Daemon/Services/SandboxdService.cs#L191) | SARIF attachments (collect_sarif) need a per-project ErrorLog location; none are produced yet. |

### §6.2 Storage layout (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Contracts/Artifacts/ArtifactPaths.cs:43`](../src/AutoDev.Contracts/Artifacts/ArtifactPaths.cs#L43) | the spec stores restricted artifacts as .json.zst; net10.0 has no zstd codec and none is pinned, so they are stored uncompressed under their own extension until a zstd package is approved. |

### §6.4 Immutability, retention and redaction (5 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs:77`](../src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs#L77) | re-read the live post by its Location (chat history, Jira comment, GitHub comment) to scan posts without a source artifact and to detect edits through ContentSha256. |
| TODO | [`src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs:113`](../src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs#L113) | purge prior blob versions and soft-deleted blobs, count WORM and legal-hold items kept, and list autodev/* fork branches without a PR after 30 days for owner approval (needs a fork branch listing). |
| TODO | [`src/AutoDev.Contracts/Artifacts/ArtifactTypes.cs:167`](../src/AutoDev.Contracts/Artifacts/ArtifactTypes.cs#L167) | the retention table has no row for tenant-level FinOps reports; kept 1 year like case artifacts. |
| TODO | [`src/AutoDev.Contracts/Artifacts/RetentionClassExtensions.cs:13`](../src/AutoDev.Contracts/Artifacts/RetentionClassExtensions.cs#L13) | confirm the 7-year period with Compliance (HIPAA minimum is 6 years). |
| TODO | [`src/AutoDev.Data/Artifacts/AzureBlobBackend.cs:69`](../src/AutoDev.Data/Artifacts/AzureBlobBackend.cs#L69) | RetentionWorkflow also purges prior blob versions and soft-deleted blobs of expired artifacts. |

### §6.5 Lineage and links (2 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Contracts/Activities/IArtifactActivities.cs:39`](../src/AutoDev.Contracts/Activities/IArtifactActivities.cs#L39) | G2 renders pr.provenance from facts and manifests |
| TODO | [`src/AutoDev.Workflows/Phases/PublishWorkflow.cs:70`](../src/AutoDev.Workflows/Phases/PublishWorkflow.cs#L70) | PhaseParameters carries no Jira key, so the block names no issue yet (contract request). |

## §7 Logging and observability

### §7.1 Correlation IDs (0 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY | [`src/AutoDev.Edge.Security/Verification/TeamsActivity.cs:66`](../src/AutoDev.Edge.Security/Verification/TeamsActivity.cs#L66) | the ;messageid= form for channel thread replies and root posts in Teams. |

### §7.2 Trace topology (0 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY | [`src/AutoDev.Observability/AutoDevTracingInterceptor.cs:19`](../src/AutoDev.Observability/AutoDevTracingInterceptor.cs#L19) | the spec describes stripping the _tracer-data header on the parent's StartChildWorkflow. |

### §7.4 Metrics (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`deploy/base/config/otel-collector.yaml:50`](../deploy/base/config/otel-collector.yaml#L50) | metrics go to Application Insights; Managed Prometheus needs remote write with Entra authentication. |

### §7.6 SLOs and alerts (3 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`deploy/base/dispatcher.yaml:120`](../deploy/base/dispatcher.yaml#L120) | the dispatcher is a generic host with no health endpoint; add one for probes. |
| TODO | [`src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs:119`](../src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs#L119) | the probe posts through the ingress probe channel (G4) and waits for the card; not built yet. |
| TODO | [`src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs:121`](../src/AutoDev.Activities.Integrations/Ops/OpsActivities.cs#L121) | synthetic probe through ingress |

## §8 Responsibility and governance

### §8.1 Roles (0 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY | [`src/AutoDev.Activities.Integrations/Approvers/RoleDirectoryOptions.cs:23`](../src/AutoDev.Activities.Integrations/Approvers/RoleDirectoryOptions.cs#L23) | the spec names only grp-autodev-approvers-&lt;team&gt;; confirm the role group names with the identity team before Production. |

### §8.4 Approval policy matrix (2 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.Integrations/Chat/ChatActivities.cs:101`](../src/AutoDev.Activities.Integrations/Chat/ChatActivities.cs#L101) | the TeamChannel rung posts to the owning team's channel once the service catalog exposes it; until then it uses the thread. |
| TODO | [`src/AutoDev.Governor/Rules/GovernedPrClassifier.cs:23`](../src/AutoDev.Governor/Rules/GovernedPrClassifier.cs#L23) | evaluate rules 1 to 7 from the artifact store, ledger and kill-switch store. |

### §8.5 Approver identity verification (7 TODO, 5 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.Integrations/Approvers/GraphRoleDirectory.cs:66`](../src/AutoDev.Activities.Integrations/Approvers/GraphRoleDirectory.cs#L66) | map them through Graph mail once a repo uses them. |
| TODO | [`src/AutoDev.Dispatcher/Relay/InboxDispatcher.cs:66`](../src/AutoDev.Dispatcher/Relay/InboxDispatcher.cs#L66) | tell an ineligible sender privately why AutoDev did not act (G2 PostPrivateNotice). |
| TODO | [`src/AutoDev.Dispatcher/Relay/InboxDispatcher.cs:101`](../src/AutoDev.Dispatcher/Relay/InboxDispatcher.cs#L101) | only the requester or case owner may reopen; the dispatcher has no requester index to check it against. |
| TODO | [`src/AutoDev.Dispatcher/Relay/InboxDispatcher.cs:117`](../src/AutoDev.Dispatcher/Relay/InboxDispatcher.cs#L117) | a missing token (signer rejection or timeout) should reach the clicker as a private notice. |
| TODO | [`src/AutoDev.GitHubApps/Directory/ConfiguredPrincipalDirectory.cs:8`](../src/AutoDev.GitHubApps/Directory/ConfiguredPrincipalDirectory.cs#L8) | resolve through Microsoft Graph (UPN, aadObjectId) and SCIM (Slack user ID) with a 15-minute cache; |
| TODO | [`src/AutoDev.Ingress/Slack/SlackEndpoints.cs:112`](../src/AutoDev.Ingress/Slack/SlackEndpoints.cs#L112) | a signer rejection should also reach the clicker as an ephemeral notice (G2 PostPrivateNotice). |
| TODO | [`src/AutoDev.Ingress/Teams/TeamsEndpoint.cs:86`](../src/AutoDev.Ingress/Teams/TeamsEndpoint.cs#L86) | a rejection should answer with a user-specific card; the interim message is sent either way. |
| VERIFY | [`src/AutoDev.Edge.Security/Verification/BotFrameworkTokenValidator.cs:22`](../src/AutoDev.Edge.Security/Verification/BotFrameworkTokenValidator.cs#L22) | the spec says the Teams SDK validates the token; Microsoft.Teams.Apps 2.2.1 exposes no standalone validator outside its ASP.NET plugin, so this follows the Bot Framework authentication rules directly. Re-check the rules (issuers for sing... |
| VERIFY | [`src/AutoDev.Edge.Security/Verification/GuestAccounts.cs:13`](../src/AutoDev.Edge.Security/Verification/GuestAccounts.cs#L13) | the portal's Entra app registration emits the acct optional claim in ID tokens; without it the UPN pattern is the remaining signal. |
| VERIFY | [`src/AutoDev.Edge.Security/Verification/TeamsOptions.cs:35`](../src/AutoDev.Edge.Security/Verification/TeamsOptions.cs#L35) | Bot Framework documents endorsements on its metadata keys; keep this on unless the metadata stops publishing them. |
| VERIFY | [`src/AutoDev.Portal/Security/PortalClaims.cs:12`](../src/AutoDev.Portal/Security/PortalClaims.cs#L12) | app role values in the Entra app registration match the ActorRole names. |
| VERIFY | [`src/AutoDev.Portal/Security/PortalSignIn.cs:49`](../src/AutoDev.Portal/Security/PortalSignIn.cs#L49) | Entra honours the acrs claims request and max_age=0 for a fresh MFA sign-in. |

### §8.6 Bot identity and attribution (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Governor/GitHub/GitHubAppTokens.cs:9`](../src/AutoDev.Governor/GitHub/GitHubAppTokens.cs#L9) | narrow tokens per repository with InstallationTokenProvider. Today one installation-wide token is used, because the team-membership reads are organization calls and that provider always narrows to one repository. |

### §8.7 Kill switches (4 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.Integrations/Control/ControlActivities.cs:34`](../src/AutoDev.Activities.Integrations/Control/ControlActivities.cs#L34) | FlagsStale needs the App Configuration provider's last successful refresh time; it is false until the provider is wired by the hosts (integration phase). |
| TODO | [`src/AutoDev.Dispatcher/Relay/InboxDispatcher.cs:72`](../src/AutoDev.Dispatcher/Relay/InboxDispatcher.cs#L72) | post the "queued while intake is paused" notice once per thread. |
| TODO | [`src/AutoDev.Dispatcher/Relay/IntakeGate.cs:11`](../src/AutoDev.Dispatcher/Relay/IntakeGate.cs#L11) | the App Configuration flag is the fast path (30 s refresh, K2 assumed after 5 min unreachable); the flag client (Microsoft.FeatureManagement with App Configuration) is not wired, so the durable store is read instead. |
| TODO | [`src/AutoDev.Portal/Actions/PortalCommands.cs:182`](../src/AutoDev.Portal/Actions/PortalCommands.cs#L182) | set the App Configuration flag every gateway reads (FeatureManagement writer not pinned); K3 also batch-cancels agent activities and makes the LLM gateway deny. |
| VERIFY | [`src/AutoDev.Edge.Security/Temporal/TemporalEdgeWorkflowClient.cs:77`](../src/AutoDev.Edge.Security/Temporal/TemporalEdgeWorkflowClient.cs#L77) | batch signal input encoding through the client's data converter (codec applied) on Temporal Cloud. |

### §8.8 Audit trail (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Workflows/Cases/CaseWorkflow.Effects.cs:36`](../src/AutoDev.Workflows/Cases/CaseWorkflow.Effects.cs#L36) | ledger appends are treated as best-effort here (debt, not a park), so a ledger outage cannot loop the case. |

### §8.10 Governing AutoDev's own changes (9 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`deploy/base/agent-runner-explore.yaml:88`](../deploy/base/agent-runner-explore.yaml#L88) | build and sign the config-bundle image from the autodev-config and autodev-policy releases. |
| TODO | [`deploy/base/agent-runner-implement.yaml:87`](../deploy/base/agent-runner-implement.yaml#L87) | build and sign the config-bundle image from the autodev-config and autodev-policy releases. |
| TODO | [`deploy/base/integrations.yaml:84`](../deploy/base/integrations.yaml#L84) | build and sign the config-bundle image from the autodev-config and autodev-policy releases. |
| TODO | [`deploy/base/llm-steps.yaml:83`](../deploy/base/llm-steps.yaml#L83) | build and sign the config-bundle image from the autodev-config and autodev-policy releases. |
| TODO | [`deploy/base/sandbox-controller.yaml:86`](../deploy/base/sandbox-controller.yaml#L86) | build and sign the config-bundle image from the autodev-config and autodev-policy releases. |
| TODO | [`deploy/base/verify-runner.yaml:84`](../deploy/base/verify-runner.yaml#L84) | build and sign the config-bundle image from the autodev-config and autodev-policy releases. |
| TODO | [`src/AutoDev.Activities.LlmSteps/Config/ConfigBundleLoader.cs:20`](../src/AutoDev.Activities.LlmSteps/Config/ConfigBundleLoader.cs#L20) | verify the signed config release before loading in Production. |
| TODO | [`src/AutoDev.Governor/Rules/ConfigChangeRules.cs:22`](../src/AutoDev.Governor/Rules/ConfigChangeRules.cs#L22) | the spec names the controls, not their evidence; the paths, the MCR folder and the check names are AutoDev conventions in GovernorOptions. Tool allowlist changes are treated as widening until a diff-aware comparison exists. |
| TODO | [`src/AutoDev.Policy/PolicyLoader.cs:22`](../src/AutoDev.Policy/PolicyLoader.cs#L22) | verify the signed release (signature over the file hashes) before loading in Production. |

## §9 Security and compliance

### §9.1 Threat model (3 TODO, 4 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Ingress/IngressOptions.cs:13`](../src/AutoDev.Ingress/IngressOptions.cs#L13) | one ingress per tenant is assumed; routing a shared Slack workspace to tenants by channel is not built. |
| TODO | [`src/AutoDev.LlmGateway/GatewayServiceCollectionExtensions.cs:27`](../src/AutoDev.LlmGateway/GatewayServiceCollectionExtensions.cs#L27) | Workload Identity Federation is not built; use per-workspace keys |
| TODO | [`src/AutoDev.Policy/Changesets/SecretScanner.cs:9`](../src/AutoDev.Policy/Changesets/SecretScanner.cs#L9) | run gitleaks with the organization ruleset on every changeset; these patterns are the in-process floor. |
| VERIFY | [`src/AutoDev.Activities.LlmSteps/Claude/AnthropicLlmClient.cs:50`](../src/AutoDev.Activities.LlmSteps/Claude/AnthropicLlmClient.cs#L50) | Workload Identity Federation for the HIPAA-ready organization; until then the gateway injects per-workspace API keys from Key Vault and workers hold no credential. |
| VERIFY | [`src/AutoDev.LlmGateway/GatewayOptions.cs:41`](../src/AutoDev.LlmGateway/GatewayOptions.cs#L41) | Workload Identity Federation for the HIPAA-ready organization. Off until confirmed. |
| VERIFY | [`src/AutoDev.Portal/Security/SecurityHeaders.cs:6`](../src/AutoDev.Portal/Security/SecurityHeaders.cs#L6) | Blazor's built-in reconnect UI under style-src 'self'; it is cosmetic if blocked. |
| VERIFY | [`src/AutoDev.Sandbox.Daemon/Workspace/FileTypeProbe.cs:48`](../src/AutoDev.Sandbox.Daemon/Workspace/FileTypeProbe.cs#L48) | SystemNative_LStat is the runtime's internal PAL export (stable since .NET Core 2); the FIFO and device tests in AutoDev.Sandbox.Tests fail if a runtime upgrade changes it. |

### §9.2 Vendor, BAA and feature eligibility (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Contracts/Temporal/AutoDevDataConverter.cs:21`](../src/AutoDev.Contracts/Temporal/AutoDevDataConverter.cs#L21) | a payload converter that refuses dataClass=phi values; contract records carry no PHI by construction, so this is a second layer that needs a data-class marker on records first. |

### §9.4 Data handling and retention (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Edge.Security/Inbox/RawPayloadStore.cs:21`](../src/AutoDev.Edge.Security/Inbox/RawPayloadStore.cs#L21) | the inbox prefix needs the same 30-day retention rule as raw case artifacts (RetentionWorkflow, G2). |

## §10 Scalability, reliability and cost

### §10.1 Scaling units and signals (4 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`deploy/base/dispatcher.yaml:165`](../deploy/base/dispatcher.yaml#L165) | add the inbox lag (custom metric) signal once a custom-metrics adapter exposes it; CPU is the only signal wired. |
| TODO | [`deploy/base/governor.yaml:197`](../deploy/base/governor.yaml#L197) | add the check-run backlog signal once a custom-metrics adapter exposes it; CPU is the only signal wired. |
| TODO | [`deploy/base/ingress.yaml:223`](../deploy/base/ingress.yaml#L223) | add the RPS signal once a custom-metrics adapter exposes it; CPU is the only signal wired. |
| TODO | [`deploy/base/llm-gateway.yaml:210`](../deploy/base/llm-gateway.yaml#L210) | add the RPS signal once a custom-metrics adapter exposes it; CPU is the only signal wired. |
| VERIFY | [`deploy/sandbox/runtimeclass-kata.yaml:4`](../deploy/sandbox/runtimeclass-kata.yaml#L4) | handler name and per-pod overhead on the target AKS version (the spec budgets a flat 600Mi per pod). |

### §10.3 LLM rate limiting with priority lanes (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.LlmGateway/Lanes/LaneAdmission.cs:11`](../src/AutoDev.LlmGateway/Lanes/LaneAdmission.cs#L11) | correct buckets from each response's Usage and calibrate from the rate-limit response headers. |

### §10.4 Idempotency keys per side effect (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.GitHubWriter/GitHubActivities.cs:140`](../src/AutoDev.Activities.GitHubWriter/GitHubActivities.cs#L140) | closing the superseded PR needs a state PATCH that the proxy allowlist does not grant; it is commented instead. |

### §10.10 Cost model and budget enforcement (4 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`src/AutoDev.Activities.FinOps/ClaudeCostReportClient.cs:13`](../src/AutoDev.Activities.FinOps/ClaudeCostReportClient.cs#L13) | the Usage and Cost Analytics API (beta analytics-usage-cost-2026-08-24) is open decision 22; this legacy report is the conservative fallback the spec names. |
| TODO | [`src/AutoDev.Activities.Integrations/Artifacts/ArtifactFactsActivities.cs:106`](../src/AutoDev.Activities.Integrations/Artifacts/ArtifactFactsActivities.cs#L106) | the p50 and p90 pre-flight estimate by repo, kind and size needs outcome history; a configured draft-PR figure stands in until CollectOutcomeMetrics exists. |
| TODO | [`src/AutoDev.Data/Budget/BudgetRules.cs:16`](../src/AutoDev.Data/Budget/BudgetRules.cs#L16) | budgets reset at tenant midnight; until tenant time zones are configured the day is the UTC day. |
| TODO | [`src/AutoDev.LlmGateway/Proxy/AdmissionMiddleware.cs:15`](../src/AutoDev.LlmGateway/Proxy/AdmissionMiddleware.cs#L15) | deny P2 and P3 here at 100% of the tenant daily budget; today IBudgetLedger enforces it at reservation in the workers. |
| VERIFY | [`src/AutoDev.Activities.FinOps/ClaudeCostReportClient.cs:47`](../src/AutoDev.Activities.FinOps/ClaudeCostReportClient.cs#L47) | amounts are in cents of USD on the legacy cost report; confirm against a staging organization. |

## §11 .NET blueprint

### §11.1 Solution layout (1 TODO, 0 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`deploy/sandbox/Dockerfile:29`](../deploy/sandbox/Dockerfile#L29) | further toolchains (Python, Java) when repos that need them are onboarded. |

### §11.2 Packages (1 TODO, 9 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`deploy/sandbox/Dockerfile:5`](../deploy/sandbox/Dockerfile#L5) | pin both base images by digest. |
| VERIFY | [`deploy/sandbox/Dockerfile:23`](../deploy/sandbox/Dockerfile#L23) | pin NODE_VERSION and its SHA-256 in the build instead of trusting the downloaded list. |
| VERIFY | [`src/AutoDev.Activities.Integrations/Approvers/GraphRoleDirectory.cs:18`](../src/AutoDev.Activities.Integrations/Approvers/GraphRoleDirectory.cs#L18) | the Graph request shapes ($filter on displayName, transitiveMembers/microsoft.graph.user with $top=999 and @odata.nextLink paging) against the tenant. |
| VERIFY | [`src/AutoDev.Activities.Integrations/Chat/SlackChannel.cs:77`](../src/AutoDev.Activities.Integrations/Chat/SlackChannel.cs#L77) | SlackNet 0.20.1 sends form content as the body and adds the bot token header; blocks travel as a JSON string, which Slack accepts for form-encoded chat.* calls. |
| VERIFY | [`src/AutoDev.Activities.Integrations/Chat/TeamsChannel.cs:62`](../src/AutoDev.Activities.Integrations/Chat/TeamsChannel.cs#L62) | Microsoft.Teams.Apps 2.2.1 serializes TeamsAttachment.Content as given (a JsonElement here). |
| VERIFY | [`src/AutoDev.Activities.Integrations/Control/KeyVaultEs256Signer.cs:22`](../src/AutoDev.Activities.Integrations/Control/KeyVaultEs256Signer.cs#L22) | Key Vault returns ES256 signatures as the 64-byte r\|\|s (IEEE P1363) form that Es256.Verify expects. |
| VERIFY | [`src/AutoDev.Edge.Security/Identity/GraphActorDirectory.cs:15`](../src/AutoDev.Edge.Security/Identity/GraphActorDirectory.cs#L15) | Graph request shapes ($filter on mail/userPrincipalName, checkMemberGroups with at most 20 IDs per call) and the Slack is_stranger flag on users.info. |
| VERIFY | [`src/AutoDev.Edge.Security/Signing/KeyVaultTokenSigner.cs:12`](../src/AutoDev.Edge.Security/Signing/KeyVaultTokenSigner.cs#L12) | SignDataAsync(ES256) on Managed HSM returns the raw IEEE P1363 r\|\|s signature (64 bytes) that JWS and Es256.Verify expect; a DER signature is rejected here rather than published. |
| VERIFY | [`src/AutoDev.GitHubApps/KeyVaultGitHubAppJwtSigner.cs:11`](../src/AutoDev.GitHubApps/KeyVaultGitHubAppJwtSigner.cs#L11) | CryptographyClient.SignDataAsync(RS256) on Azure.Security.KeyVault.Keys 4.10.2 hashes locally and returns the raw PKCS#1 v1.5 signature that GitHub accepts; confirm against a staging App before build. |
| VERIFY | [`src/AutoDev.Governor/GitHub/OctokitGovernorGitHub.cs:9`](../src/AutoDev.Governor/GitHub/OctokitGovernorGitHub.cs#L9) | Octokit 14 member names used here (PullRequest.Review.GetAll, Check.Run.GetAllForReference, Organization.Team.GetByName) and that the eval gate reports as a check run rather than a commit status. |

### §11.3 Parent case workflow, child workflows and an approval Update with a timeout (0 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY | [`tests/AutoDev.Workflows.Tests/Support/CaseHarness.cs:147`](../tests/AutoDev.Workflows.Tests/Support/CaseHarness.cs#L147) | on the 1.22 time-skipping server, awaiting the result of a run started by update-with-start does not skip time automatically (a plain start plus update does). Tests that need long timers call SkipAsync instead. |

### §11.4 One LLM-step activity with the Anthropic C# SDK (0 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY | [`src/AutoDev.Activities.LlmSteps/Claude/ResponseHeaderCapture.cs:7`](../src/AutoDev.Activities.LlmSteps/Claude/ResponseHeaderCapture.cs#L7) | Anthropic 13.12.0 exposes ErrorCode, RequestID and WorkspaceID on AnthropicApiException but no header accessor, so this handler sits in ClientOptions.Handlers and records the header per call through an async-local scope. Re-check when up... |

### §11.5 OpenTelemetry and Temporal hosting (0 TODO, 1 VERIFY)

| Kind | Where | What |
|---|---|---|
| VERIFY | [`src/AutoDev.Observability/ObservabilityHostExtensions.cs:52`](../src/AutoDev.Observability/ObservabilityHostExtensions.cs#L52) | exception recording off for ASP.NET Core and HttpClient (option names checked against 1.21.0). |

### §11.6 Testing strategy (2 TODO, 2 VERIFY)

| Kind | Where | What |
|---|---|---|
| TODO | [`tests/AutoDev.Evals/EvalRunner.cs:23`](../tests/AutoDev.Evals/EvalRunner.cs#L23) | Opus judge at high effort, trusted only at kappa >= 0.6 against two human raters on 50 items; run on Message Batches in the eval organization |
| TODO | [`tests/AutoDev.Evals/Graders/HiddenTestGrader.cs:6`](../tests/AutoDev.Evals/Graders/HiddenTestGrader.cs#L6) | live runs execute the hidden tests in a verify sandbox at the base SHA plus the changeset; |
| VERIFY | [`src/AutoDev.Sandbox.Controller/Provisioning/DockerSandboxdLauncher.cs:22`](../src/AutoDev.Sandbox.Controller/Provisioning/DockerSandboxdLauncher.cs#L22) | exercised manually with Docker; the automated tests use the in-process launcher. |
| VERIFY | [`tests/AutoDev.Workflows.Tests/Support/CaseHarness.cs:97`](../tests/AutoDev.Workflows.Tests/Support/CaseHarness.cs#L97) | on the 1.22 test server, server time stops once a run started by update-with-start closes, so the sleep that spans the close never returns; each step is bounded in real time and the state decides. |
