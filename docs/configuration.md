# Configuration

Every `AutoDev:*` setting, generated from the options classes under `src/`. Do not edit this page by hand;
regenerate it from the `AutoDev` folder after changing an options class:

```bash
python3 docs/tools/make-config.py
```

## How settings are supplied

- **Sources, last wins:** `appsettings.json`, `appsettings.{Environment}.json`, user-secrets (Development only),
  environment variables, command-line arguments. In an environment variable, `:` becomes `__`:
  `AutoDev__Temporal__Namespace`.
- **`AutoDev:Mode`** is `Local` (the default) or `Production`. Local registers in-memory and fake integrations;
  Production registers the real ones and fails start-up when a required setting is missing (`ValidateOnStart`).
- **Secrets never go in appsettings or in this repository.**
  - Production reads most secrets from Key Vault at run time through the pod's workload identity: options
    ending in `Secret`, `SecretId`, `KeyUri` or `VaultUri` hold a Key Vault URI, never the value.
  - The few secrets that are plain settings (the Temporal API key and payload codec keys) reach the pod as
    environment variables from the Key Vault CSI driver (see `deploy/README.md`).
  - Local runs use user-secrets or the values the AppHost generates for each run.
- **Keys with `{index}` or `{key}`** are list items or dictionary entries, for example
  `AutoDev__Temporal__PayloadKeys__k2026a`.
- **`TimeSpan` values** use `[d.]hh:mm:ss`, for example `00:10:00` for 10 minutes.

## Other variables

| Variable | Read by | Meaning |
|---|---|---|
| `BUILD_ID` | Workflow hosts, Observability | The Worker Deployment build ID and `service.version`. Required in Production. |
| `OTEL_EXPORTER_OTLP_*` | Every host | Standard OpenTelemetry exporter settings (endpoint, protocol, headers). |
| `ANTHROPIC_OPEN_TELEMETRY*` | Every host | **Forbidden.** Start-up fails when any is set (spec 7.7); `deploy/tools/check-manifests.py` fails CI too. |
| `AUTODEV_TEST_PG` | Test projects | PostgreSQL connection string; the PostgreSQL tests skip when it is unset. |
| `AUTODEV_REGENERATE_HISTORIES` | `AutoDev.Replay.Tests` | `1` rewrites the golden histories instead of replaying them. |

## Keys read directly

Read with `config[...]` rather than through an options class.

| Key | Meaning | Read in |
|---|---|---|
| `AutoDev:Environment` | The `deployment.environment` resource attribute; defaults to the host environment name. | `AutoDev.Observability` |
| `AutoDev:Mode` | `Local` (default) or `Production`. Selects fakes or real integrations; Production fails fast on missing settings. | `AutoDev.Activities.FinOps`, `AutoDev.Activities.GitHubWriter`, `AutoDev.Activities.Integrations`, `AutoDev.Activities.LlmSteps`, `AutoDev.Agents`, `AutoDev.Data`, `AutoDev.Edge.Security`, `AutoDev.Hosts.Workers`, `AutoDev.LlmGateway`, `AutoDev.Policy`, `AutoDev.ReplayRunner`, `AutoDev.Sandbox.Controller`, `AutoDev.Sandbox.Daemon`, `AutoDev.Workflows` |
| `AutoDev:Tenant` | The `autodev.tenant` resource attribute on every span and metric. | `AutoDev.Observability` |
| `BUILD_ID` | The Worker Deployment build ID and `service.version`. Required in Production. | `AutoDev.Hosts.Workers`, `AutoDev.Observability`, `AutoDev.Workflows` |

## Other sections

Sections bound by a third-party library or read without an options class here.

| Section | Declared in |
|---|---|
| `AutoDev:Chat:TeamsBot` | [`WorkerHost`](../src/AutoDev.Hosts.Workers/WorkerHost.cs) |

## `AutoDev:Agents`

Bound to [`AgentOptions`](../src/AutoDev.Agents/AgentOptions.cs) in `AutoDev.Agents`.

Options bound from `AutoDev:Agents`.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Agents:RunTokenKeyBase64` | `string` | (empty) | Base64 key (at least 32 bytes) the runner and the sandbox controller derive per-run `sandboxd` tokens from. Production binds it from Key Vault through configuration; Local mode from user-secrets or the environment. |
| `AutoDev:Agents:Sandbox` | `string` | `"InMemory"` | `Grpc` (real `sandboxd` pods) or `InMemory` (Local mode only). |
| `AutoDev:Agents:SandboxControllerEndpoint` | `string?` |  | Base address of the sandbox controller's internal attempt API (`SandboxAttemptApi`), which a retried attempt calls to re-acquire its sandbox. Required with `Grpc`; `https` in Production (mTLS). |
| `AutoDev:Agents:ClientCertificatePemPath` | `string?` |  | Client certificate (PEM) for mTLS to `sandboxd` and the sandbox controller. |
| `AutoDev:Agents:ClientKeyPemPath` | `string?` |  | Client key (PEM) for mTLS to `sandboxd` and the sandbox controller. |
| `AutoDev:Agents:ToolProfile` | `string` | `"A"` | Tool profile A (strict custom tools). Profile B (Section 5.6) is selected only if the eligibility test fails. |

## `AutoDev:ApprovalSigner`

Bound to [`SignerOptions`](../src/AutoDev.ApprovalSigner/Minting/SignerOptions.cs) in `AutoDev.ApprovalSigner`.

Settings of `autodev-approval-signer` (`AutoDev:ApprovalSigner`, spec Sections 3.1 and 8.5).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:ApprovalSigner:Tenant` | `string` | (empty) | The tenant whose ledger chain records mints and rejections. |
| `AutoDev:ApprovalSigner:AllowedCallerAppIds` | `List<string>` | (empty) | Production: the Entra client IDs (`azp`/`appid`) of the ingress and portal workload identities, the only callers allowed. |
| `AutoDev:ApprovalSigner:CallerAuthority` | `string?` |  | Production: the Entra authority that issues caller tokens. |
| `AutoDev:ApprovalSigner:CallerAudience` | `string?` |  | Production: the signer's application ID URI (the caller token audience). |
| `AutoDev:ApprovalSigner:ActorHashKey` | `string?` |  | Base64 HMAC key for actor `idHash` values in logs (spec Section 7.1); Key Vault in production. |
| `AutoDev:ApprovalSigner:RejectionAlertThreshold` | `int` | `5` | Rejections per identity within RejectionWindow that raise the P2 alert (spec Section 8.5). |
| `AutoDev:ApprovalSigner:RejectionWindow` | `TimeSpan` | `00:10:00` | The rejection alert window. |

## `AutoDev:ApprovalSigner:Client`

Bound to [`SignerClientOptions`](../src/AutoDev.Edge.Security/Signer/ApprovalSignerClient.cs) in `AutoDev.Edge.Security`.

Settings of callers of `autodev-approval-signer` (`AutoDev:ApprovalSigner:Client`).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:ApprovalSigner:Client:BaseUrl` | `Uri?` |  | The signer's internal base URL. |
| `AutoDev:ApprovalSigner:Client:Audience` | `string?` |  | Production: the signer's Entra application ID URI; callers present a managed-identity token for it. TODO(spec §3.2): the mTLS alternative (service mesh identity) is not set up; managed-identity tokens are the only path built. |
| `AutoDev:ApprovalSigner:Client:Timeout` | `TimeSpan` | `TimeSpan.FromMilliseconds(1500)` | The per-call budget; ingress must still acknowledge Slack within 3 s. |

## `AutoDev:ApprovalSigner:Key`

Bound to [`SigningKeyOptions`](../src/AutoDev.Edge.Security/Signing/TokenSignerRegistration.cs) in `AutoDev.Edge.Security`.

Settings of one signing key: `{section}:KeyId` (the published `kid`) and `{section}:KeyUri` (Key Vault).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:ApprovalSigner:Key:KeyId` | `string?` |  | The key ID published in TrustedKeys. |
| `AutoDev:ApprovalSigner:Key:KeyUri` | `Uri?` |  | The versioned Key Vault or Managed HSM key URI (Production). |

## `AutoDev:ArtifactFacts`

Bound to [`ArtifactFactsOptions`](../src/AutoDev.Activities.Integrations/Artifacts/ArtifactFactsOptions.cs) in `AutoDev.Activities.Integrations`.

Options of ArtifactFactsActivities, bound from `AutoDev:ArtifactFacts` (spec Sections 5.2 and 10.10).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:ArtifactFacts:DraftPrEstimateUsd` | `decimal` | `6.50m` | The pre-flight estimate shown on the approval card, in USD. Section 10.10 gives about $6.50 for an average draft-PR case. |

## `AutoDev:Artifacts`

Bound to [`ArtifactStoreOptions`](../src/AutoDev.Data/ArtifactStoreOptions.cs) in `AutoDev.Data`.

Options bound from `AutoDev:Artifacts`.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Artifacts:Store` | `string?` |  | `InMemory`, `FileSystem` or `AzureBlob`. Defaults by mode: Local is InMemory, Production is AzureBlob. |
| `AutoDev:Artifacts:Environment` | `string` | `"dev"` | The `{env}` path segment: dev, staging or prod. |
| `AutoDev:Artifacts:LocalRoot` | `string?` |  | Root folder of the FileSystem store. |
| `AutoDev:Artifacts:Accounts` | `Dictionary<string, Uri>` | (empty) | Blob service URI per tenant (the logical root `autodev-artifacts-{tenant}`); credentials come from Azure.Identity. |
| `AutoDev:Artifacts:LedgerAnchorAccount` | `Uri?` |  | Blob service URI holding the `ledger-anchors` container. |
| `AutoDev:Artifacts:EncryptionKeyIds` | `Dictionary<string, string>` | (empty) | The CMK label recorded in manifests per container, for example `clean` = `kv-autodev-clean-cmk/7`. |
| `AutoDev:Artifacts:LockWormPolicies` | `bool` | `true` | WORM policy mode for approvals, policy decisions and anchors: Locked in production (Section 6.4). |

## `AutoDev:Chat`

Bound to [`ChatOptions`](../src/AutoDev.Activities.Integrations/Chat/ChatOptions.cs) in `AutoDev.Activities.Integrations`.

Options bound from `AutoDev:Chat` (spec Sections 2.4, 6.5, 8.6 and 10.5). Tokens come from Key Vault, never from here.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Chat:Channels` | `string?` |  | `Fake` (records posts) or `Live` (Slack and Teams). Defaults by mode: Local is Fake, Production is Live. |
| `AutoDev:Chat:PortalBaseUrl` | `Uri` | `https://autodev.ssi.invalid/` | The portal base URL; the only host chat links may point at (Section 6.5). |
| `AutoDev:Chat:OpsPlatform` | `ChatPlatform` | `ChatPlatform.Slack` | The platform of `#autodev-ops`. |
| `AutoDev:Chat:OpsChannel` | `string` | (empty) | The `#autodev-ops` channel (Slack channel ID or Teams conversation ID). |
| `AutoDev:Chat:ShadowChannels` | `Dictionary<ChatPlatform, string>` | (empty) | The `#autodev-shadow` channel per platform (L0 output, Section 8.3). |
| `AutoDev:Chat:SlackBotToken` | `string?` |  | The Slack bot token (Local only: user-secrets); Production reads SlackBotTokenSecret from Key Vault. |
| `AutoDev:Chat:SlackBotTokenSecret` | `Uri?` |  | The Key Vault secret URI of the Slack bot token. |
| `AutoDev:Chat:TeamsServiceUrl` | `Uri?` |  | The Bot Framework service URL for proactive Teams messages, for example `https://smba.trafficmanager.net/amer/`. |
| `AutoDev:Chat:TeamsBotId` | `string?` |  | The bot's Microsoft App ID (the `bot` account in proactive 1:1 conversations). |
| `AutoDev:Chat:TeamsTenantId` | `string?` |  | The Example organization Entra tenant ID (Teams proactive messages; Section 8.5). |

## `AutoDev:Control`

Bound to [`ControlOptions`](../src/AutoDev.Activities.Integrations/Control/ControlOptions.cs) in `AutoDev.Activities.Integrations`.

Options bound from `AutoDev:Control` (spec Sections 4.6 and 8.7). In production these keys are fed by Azure App Configuration (30 s refresh) through the configuration system; public keys only, never private material.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Control:PolicyVersion` | `string` | (empty) | The active `autodev-policy` release. |
| `AutoDev:Control:ConfigSnapshotId` | `string` | (empty) | The `autodev-config` snapshot in force, as an artifact ref. |
| `AutoDev:Control:ConfigSnapshotSha256` | `string` | (empty) | The SHA-256 of the config snapshot. |
| `AutoDev:Control:LlmBreakerOpen` | `bool` |  | The LLM breaker flag published by the gateway (Section 10.7). |
| `AutoDev:Control:LeaseSigningKeyId` | `Uri?` |  | Production: the Key Vault P-256 key that signs lease grants and losses (purpose LeaseSignal). |
| `AutoDev:Control:LeaseKeyId` | `string` | `"lease-signal"` | The key ID published in TrustedKeys for the lease-signal key. |
| `AutoDev:Control:TrustedKeys` | `List<TrustedKey>` (section) | (empty) | The public keys of the approval signer, dispatcher, lease signer and kill-switch tooling (Section 4.6). |
| `AutoDev:Control:TrustedKeys:{index}:KeyId` | `string` |  |  |
| `AutoDev:Control:TrustedKeys:{index}:Purpose` | `KeyPurpose` |  |  |
| `AutoDev:Control:TrustedKeys:{index}:PublicKeySpki` | `string` |  | Base64 DER SubjectPublicKeyInfo. |
| `AutoDev:Control:TrustedKeys:{index}:NotBefore` | `DateTimeOffset` |  |  |
| `AutoDev:Control:TrustedKeys:{index}:NotAfter` | `DateTimeOffset` |  |  |

## `AutoDev:Data`

Bound to [`DataOptions`](../src/AutoDev.Data/DataOptions.cs) in `AutoDev.Data`.

Options bound from `AutoDev:Data`.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Data:Store` | `string?` |  | `InMemory` or `Postgres`. Defaults by mode: Local is InMemory, Production is Postgres. |
| `AutoDev:Data:ConnectionString` | `string?` |  | Npgsql connection string without a password; Production authenticates with Entra ID tokens. |
| `AutoDev:Data:UseEntraAuth` | `bool` |  | Use an Entra ID access token as the PostgreSQL password (Azure Database for PostgreSQL). On in Production. |
| `AutoDev:Data:MigrateOnStart` | `bool` |  | Run embedded migrations at host start (under the advisory lock). |
| `AutoDev:Data:DefaultCaseCapUsd` | `decimal` | `25m` | The case cap before a tier is assigned (Section 10.10 lowest tier cap). |
| `AutoDev:Data:TenantDailyBudgetsUsd` | `Dictionary<string, decimal>` | `{ ["ssi-core"] = 600m, ["ssi-secondary"] = 150m, }` | Tenant daily budgets (Section 10.10: ssi-core $600, ssi-secondary $150). |
| `AutoDev:Data:DefaultTenantDailyBudgetUsd` | `decimal` | `150m` | Daily budget for a tenant missing from TenantDailyBudgetsUsd. |

## `AutoDev:Directory`

3 options classes bind this section, each in its own hosts. Set the keys every host that loads the section needs; keys one class does not know are ignored by it.

### `RoleDirectoryOptions` (AutoDev.Activities.Integrations)

Bound to [`RoleDirectoryOptions`](../src/AutoDev.Activities.Integrations/Approvers/RoleDirectoryOptions.cs) in `AutoDev.Activities.Integrations`.

Settings of GraphRoleDirectory, bound from `AutoDev:Directory` (spec Sections 8.1, 8.4 and 8.5). GraphBaseUrl is the same key the edge services' Graph directory reads.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Directory:GraphBaseUrl` | `Uri` | `https://graph.microsoft.com/v1.0/` | Microsoft Graph base URL. |
| `AutoDev:Directory:TeamRoleGroups` | `Dictionary<string, string>` | (empty) | The Entra group, by display name, that holds each team role (an ActorRole name), with `{team}` for the team, for example `EngineeringManager` = `grp-autodev-em-{team}`. VERIFY(spec §8.1): the spec names only `grp-autodev-approvers-<team>`; confirm the role group names with the identity team before Production. |
| `AutoDev:Directory:MaxGroupMembers` | `int` | `5_000` | A group with more members than this fails closed instead of being truncated. |

### `DirectoryOptions` (AutoDev.Edge.Security)

Bound to [`DirectoryOptions`](../src/AutoDev.Edge.Security/Identity/DirectoryOptions.cs) in `AutoDev.Edge.Security`.

Directory settings (`AutoDev:Directory`, spec Sections 8.1 and 8.5).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Directory:GraphBaseUrl` | `Uri` | `https://graph.microsoft.com/v1.0/` | Microsoft Graph base URL. |
| `AutoDev:Directory:SlackApiBaseUrl` | `Uri` | `https://slack.com/api/` | Slack Web API base URL. |
| `AutoDev:Directory:MappingCacheDuration` | `TimeSpan` | `00:15:00` | How long a Slack-to-Entra mapping is cached (spec Section 8.5: 15 min). |
| `AutoDev:Directory:RoleGroups` | `Dictionary<string, List<string>>` | (empty) | Entra group object IDs per role name (an ActorRole name), for example `PlanApprover` = every `grp-autodev-approvers-<team>` group, `SecurityChampion` = the SEC group. |
| `AutoDev:Directory:LocalSlackUsers` | `Dictionary<string, string>` | (empty) | Local mode only: Slack `{teamId}:{userId}` to Entra object ID. Configuration uses `{teamId}/{userId}`, because `:` separates configuration keys (for example `AutoDev__Directory__LocalSlackUsers__TLOCAL/ULOCAL`). |
| `AutoDev:Directory:LocalRoles` | `Dictionary<string, List<string>>` | (empty) | Local mode only: Entra object ID to role names. Users absent here and from LocalSlackUsers are unknown. |

### `DirectoryOptions` (AutoDev.GitHubApps)

Bound to [`DirectoryOptions`](../src/AutoDev.GitHubApps/Directory/DirectoryOptions.cs) in `AutoDev.GitHubApps`.

Options bound from `AutoDev:Directory`: the configured principal map (spec Section 8.5).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Directory:Principals` | `Dictionary<string, PrincipalRecord>` (section) | (empty) | Principals keyed by Entra object ID. |
| `AutoDev:Directory:Principals:{key}:EntraOid` | `string` |  |  |
| `AutoDev:Directory:Principals:{key}:Upn` | `string` |  |  |
| `AutoDev:Directory:Principals:{key}:GitHubLogin` | `string?` |  |  |
| `AutoDev:Directory:Principals:{key}:SlackUserId` | `string?` |  |  |
| `AutoDev:Directory:Principals:{key}:JiraAccountId` | `string?` |  |  |

## `AutoDev:Dispatcher`

Bound to [`DispatcherOptions`](../src/AutoDev.Dispatcher/DispatcherOptions.cs) in `AutoDev.Dispatcher`.

Settings of `autodev-dispatcher` (`AutoDev:Dispatcher`, spec Sections 3.1, 10.1 and 10.5).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Dispatcher:Tenant` | `string` | (empty) | The tenant of this deployment (case IDs, inbox rows, kill-switch scope). |
| `AutoDev:Dispatcher:BatchSize` | `int` | `16` | Rows claimed per poll. |
| `AutoDev:Dispatcher:Concurrency` | `int` | `16` | Rows relayed concurrently (spec Section 10.1: 16 per pod). |
| `AutoDev:Dispatcher:LeaseFor` | `TimeSpan` | `00:02:00` | How long a claimed row stays leased; also the retry delay (the store's not-before) of a row that failed. |
| `AutoDev:Dispatcher:IdleDelayMin` | `TimeSpan` | `TimeSpan.FromMilliseconds(200)` | Poll backoff bounds when the inbox is empty or a dependency is down. |
| `AutoDev:Dispatcher:IdleDelayMax` | `TimeSpan` | `00:00:15` |  |
| `AutoDev:Dispatcher:EnvelopeLifetime` | `TimeSpan` | `1.00:00:00` | Lifetime of dispatcher-signed envelopes (at most 72 h; verified when the workflow task runs). |
| `AutoDev:Dispatcher:PurgeInterval` | `TimeSpan` | `01:00:00` | How often expired inbox rows are purged. |
| `AutoDev:Dispatcher:ActorTokenPurgeInterval` | `TimeSpan` | `00:01:00` | How often expired actor tokens are cleared from undispatched rows (tokens live at most 5 minutes). |

## `AutoDev:Dispatcher:EnvelopeKey`

Bound to [`SigningKeyOptions`](../src/AutoDev.Edge.Security/Signing/TokenSignerRegistration.cs) in `AutoDev.Edge.Security`.

Settings of one signing key: `{section}:KeyId` (the published `kid`) and `{section}:KeyUri` (Key Vault).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Dispatcher:EnvelopeKey:KeyId` | `string?` |  | The key ID published in TrustedKeys. |
| `AutoDev:Dispatcher:EnvelopeKey:KeyUri` | `Uri?` |  | The versioned Key Vault or Managed HSM key URI (Production). |

## `AutoDev:FinOps`

Bound to [`FinOpsOptions`](../src/AutoDev.Activities.FinOps/FinOpsOptions.cs) in `AutoDev.Activities.FinOps`.

Options bound from `AutoDev:FinOps` (spec Section 10.10). The Admin key itself lives only in Key Vault.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:FinOps:Api` | `string?` |  | `Fake` or `Anthropic`. Defaults by mode: Local is Fake, Production is Anthropic. |
| `AutoDev:FinOps:AdminApiBaseUrl` | `Uri` | `https://api.anthropic.com/` | The Claude API base URL. |
| `AutoDev:FinOps:AnthropicVersion` | `string` | `"2023-06-01"` | The `anthropic-version` header of Admin API calls. |
| `AutoDev:FinOps:AdminKeySecrets` | `Dictionary<string, Uri>` | (empty) | The Admin key secret per tenant, in the separate PIM-gated vault only `autodev-finops` can read. |
| `AutoDev:FinOps:AdminKey` | `string?` |  | Local only: an Admin key from user-secrets (never set in Production). |
| `AutoDev:FinOps:DriftAlertPercent` | `decimal` | `5m` | Drift above this percentage alerts (Section 10.10: 5%). |
| `AutoDev:FinOps:StaleHoldAge` | `TimeSpan` | `01:00:00` | Holds this old at reconciliation are committed in full (a lost worker never committed them). |

## `AutoDev:GitHubReader`

Bound to [`GitHubReaderOptions`](../src/AutoDev.Activities.Integrations/GitHub/GitHubReaderOptions.cs) in `AutoDev.Activities.Integrations`.

Options bound from `AutoDev:GitHubReader`: the read-only App of the integrations pool (spec Section 8.6).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:GitHubReader:Api` | `string?` |  | `Fake` or `GitHub`. Defaults by mode: Local is Fake, Production is GitHub. |
| `AutoDev:GitHubReader:App` | `GitHubAppOptions` (section) | (empty) | The read-only App (Contents, Pull requests and Members read; no write permission). |
| `AutoDev:GitHubReader:App:ClientId` | `string` | (empty) | The App's client ID, used as the JWT `iss` claim. |
| `AutoDev:GitHubReader:App:BaseAddress` | `Uri` | `https://api.github.com/` | Every request goes to this base address: `autodev-github-proxy` in production (Section 3.1), the GitHub API directly only in Local mode. |
| `AutoDev:GitHubReader:App:SigningKeyId` | `Uri?` |  | The Key Vault key that signs the App JWT (RS256, non-exportable), for example `https://kv-autodev-gh.vault.azure.net/keys/writer-app`. |
| `AutoDev:GitHubReader:App:PrivateKeyPem` | `string?` |  | Local fallback: the App private key in PEM form, from user-secrets or an environment variable. Refused in Production. |
| `AutoDev:GitHubReader:App:Installations` | `Dictionary<string, long>` | (empty) | Installation ID per account (target org and bot org), for example `ssi` and `ssi-autodev`. |

## `AutoDev:GitHubWriter`

Bound to [`GitHubWriterOptions`](../src/AutoDev.Activities.GitHubWriter/GitHubWriterOptions.cs) in `AutoDev.Activities.GitHubWriter`.

Options bound from `AutoDev:GitHubWriter` (spec Sections 3.1 and 8.6).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:GitHubWriter:BotOrg` | `string` | (empty) | The bot organization that owns the per-repo forks, for example `ssi-autodev`. |
| `AutoDev:GitHubWriter:Tenant` | `string` | (empty) | The tenant this worker serves (one Temporal namespace per tenant); used for ledger events of PR-only requests. |
| `AutoDev:GitHubWriter:Api` | `string?` |  | `Fake` (in-memory GitHub) or `GitHub`. Defaults by mode: Local is Fake, Production is GitHub. |
| `AutoDev:GitHubWriter:App` | `GitHubAppOptions` (section) | (empty) | The Writer App. |
| `AutoDev:GitHubWriter:App:ClientId` | `string` | (empty) | The App's client ID, used as the JWT `iss` claim. |
| `AutoDev:GitHubWriter:App:BaseAddress` | `Uri` | `https://api.github.com/` | Every request goes to this base address: `autodev-github-proxy` in production (Section 3.1), the GitHub API directly only in Local mode. |
| `AutoDev:GitHubWriter:App:SigningKeyId` | `Uri?` |  | The Key Vault key that signs the App JWT (RS256, non-exportable), for example `https://kv-autodev-gh.vault.azure.net/keys/writer-app`. |
| `AutoDev:GitHubWriter:App:PrivateKeyPem` | `string?` |  | Local fallback: the App private key in PEM form, from user-secrets or an environment variable. Refused in Production. |
| `AutoDev:GitHubWriter:App:Installations` | `Dictionary<string, long>` | (empty) | Installation ID per account (target org and bot org), for example `ssi` and `ssi-autodev`. |

## `AutoDev:Governor`

Bound to [`GovernorOptions`](../src/AutoDev.Governor/GovernorOptions.cs) in `AutoDev.Governor`.

Settings of the Governor GitHub App (`AutoDev:Governor`, spec Sections 3.1, 8.4, 8.6 and 8.10).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Governor:WebhookSecret` | `string?` |  | The Governor app's webhook secret (Key Vault in production). |
| `AutoDev:Governor:AppClientId` | `string?` |  | The Governor app's client ID: the `iss` of its app JWTs. |
| `AutoDev:Governor:InstallationId` | `long` |  | The installation of the Governor app on the organization. |
| `AutoDev:Governor:AppKeyUri` | `Uri?` |  | The versioned Key Vault RSA key that signs app JWTs (RS256, non-exportable). |
| `AutoDev:Governor:LocalAppPrivateKeyPem` | `string?` |  | Local mode only: a PEM private key of a test app (user-secrets). |
| `AutoDev:Governor:ConfigRepos` | `List<string>` | (empty) | The repos governed by the Section 8.10 rules, `owner/name`: `autodev-config` and `autodev-policy`. |
| `AutoDev:Governor:ReconcileRepos` | `List<string>` | (empty) | Other onboarded repos whose open PRs the reconciler re-evaluates every 10 minutes. |
| `AutoDev:Governor:AiPlatformTeam` | `string` | (empty) | CODEOWNER teams of the config repos, `org/team-slug` (spec Section 8.10: AI Platform and Security). |
| `AutoDev:Governor:SecurityTeam` | `string` | (empty) |  |
| `AutoDev:Governor:RaiBoardTeam` | `string` | (empty) | The RAI Board delegates team, `org/team-slug`: sign-off for a new agent or a wider tool allowlist. |
| `AutoDev:Governor:EvidenceChecks` | `List<string>` | (empty) | Checks that must have succeeded on the head SHA: the offline eval gate (spec Section 8.10). |
| `AutoDev:Governor:ModelChangePaths` | `List<string>` | (empty) | Paths whose change is a model change and needs a Model Change Record. AutoDev convention: `agents/*/model.yaml`. |
| `AutoDev:Governor:ToolPolicyPaths` | `List<string>` | (empty) | Tool allowlist files. AutoDev convention: `agents/*/tools.yaml`. |
| `AutoDev:Governor:AgentManifestPattern` | `string` | `"agents/*/agent.yaml"` | The manifest whose addition is a new agent. AutoDev convention: `agents/*/agent.yaml`. |
| `AutoDev:Governor:ModelChangeRecordPrefix` | `string` | `"change-records/mcr/"` | Where Model Change Records are added. AutoDev convention: `change-records/mcr/`. |
| `AutoDev:Governor:WriterLogin` | `string` | `"autodev-writer[bot]"` | The Writer app's bot login: commits it authored make a PR governed (spec Section 8.4). |
| `AutoDev:Governor:ReconcileInterval` | `TimeSpan` | `00:10:00` | How often open PRs are re-evaluated (spec Section 8.4: every 10 min). |

## `AutoDev:Ingress`

Bound to [`IngressOptions`](../src/AutoDev.Ingress/IngressOptions.cs) in `AutoDev.Ingress`.

Settings of `autodev-ingress` (`AutoDev:Ingress`, spec Sections 3.1, 3.2 and 10.1).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Ingress:Tenant` | `string` | (empty) | The tenant this deployment serves (storage account and inbox rows). TODO(spec §9.1): one ingress per tenant is assumed; routing a shared Slack workspace to tenants by channel is not built. |
| `AutoDev:Ingress:GitHubWebhookSecret` | `string?` |  | The GitHub App webhook secret (Key Vault in production). |
| `AutoDev:Ingress:GitHubBranchPrefix` | `string` | `"autodev/"` | Only PRs whose head ref starts with this prefix are AutoDev's (spec Section 8.6: `autodev/{caseId}/v{n}`). |
| `AutoDev:Ingress:SlackMaxBytes` | `int` | `512 * 1024` | Request body caps per source; larger requests get 413 before any parsing. |
| `AutoDev:Ingress:TeamsMaxBytes` | `int` | `512 * 1024` |  |
| `AutoDev:Ingress:GitHubMaxBytes` | `int` | `5 * 1024 * 1024` |  |
| `AutoDev:Ingress:DevMaxBytes` | `int` | `64 * 1024` |  |
| `AutoDev:Ingress:SlackPermitsPerSecond` | `int` | `50` | Sustained requests per second per source (token bucket; bursts up to twice this). |
| `AutoDev:Ingress:TeamsPermitsPerSecond` | `int` | `50` |  |
| `AutoDev:Ingress:GitHubPermitsPerSecond` | `int` | `50` |  |
| `AutoDev:Ingress:DevPermitsPerSecond` | `int` | `5` |  |

## `AutoDev:Jira`

Bound to [`JiraOptions`](../src/AutoDev.Activities.Integrations/Jira/JiraOptions.cs) in `AutoDev.Activities.Integrations`.

Options bound from `AutoDev:Jira`.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Jira:Client` | `string?` |  | `Fake` or `Live`. Defaults by mode: Local is Fake, Production is Live. |
| `AutoDev:Jira:BaseUrl` | `Uri?` |  | The Jira Cloud site, for example `https://ccstaffing.atlassian.net/`. |
| `AutoDev:Jira:Auth` | `JiraAuthMode` | `JiraAuthMode.ApiToken` | The authentication mode. |
| `AutoDev:Jira:Email` | `string?` |  | The service account email for API-token auth. |
| `AutoDev:Jira:ApiTokenSecret` | `Uri?` |  | The Key Vault secret URI holding the API token (Production). |
| `AutoDev:Jira:ApiToken` | `string?` |  | Local only: the API token from user-secrets. |
| `AutoDev:Jira:EntraScope` | `string?` |  | The Entra scope for Entra. |
| `AutoDev:Jira:StatusNames` | `Dictionary<JiraTarget, string>` | `{ [JiraTarget.Triaged] = "Triaged", [JiraTarget.InReview] = "In Review", [JiraTarget.Done] = "Done", [JiraTarget.WontDo] = "Won't Do", [J...` | The status name each target maps to (workflows differ per project). |
| `AutoDev:Jira:SecurityLevelId` | `string?` |  | The Jira security level ID for security-sensitive issues (Section 6.5: AppSec intake). |
| `AutoDev:Jira:PrivacyProjectKey` | `string` | `"PRIV"` | The project for privacy tickets. |
| `AutoDev:Jira:SecurityProjectKey` | `string` | `"SEC"` | The project for SEC rotation tickets. |

## `AutoDev:Llm`

Bound to [`LlmOptions`](../src/AutoDev.Activities.LlmSteps/LlmOptions.cs) in `AutoDev.Activities.LlmSteps`.

Options bound from `AutoDev:Llm`.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Llm:ConfigPath` | `string` | (empty) | The mounted `autodev-config` release directory. |
| `AutoDev:Llm:Client` | `string` | `"Scripted"` | `Anthropic` (the official SDK) or `Scripted` (Local mode and tests only). |
| `AutoDev:Llm:GatewayUrl` | `Uri?` |  | The `autodev-llm-gateway` URL. Required in Production: workers never hold a Claude API key. |
| `AutoDev:Llm:MaxRetries` | `int` | `2` | SDK retries for 408, 409, 429 and 5xx (spec Section 10.3: 2, honoring `retry-after`). |
| `AutoDev:Llm:StepRequestTimeout` | `TimeSpan` | `00:08:00` | Per-request timeout of non-streaming steps, below the activity's 10-minute StartToClose (spec Section 5.2). |
| `AutoDev:Llm:LocalScriptPath` | `string?` |  | Local mode: a directory of canned responses (`{step-or-agent}.json`) for the scripted client. |

## `AutoDev:LlmGateway`

Bound to [`GatewayOptions`](../src/AutoDev.LlmGateway/GatewayOptions.cs) in `AutoDev.LlmGateway`.

Options bound from `AutoDev:LlmGateway` (spec Sections 9.1 and 10.3).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:LlmGateway:Upstream` | `Uri` | `https://api.anthropic.com` | The Claude API origin. |
| `AutoDev:LlmGateway:LaneWorkspaces` | `Dictionary<LlmLane, string>` | `{ [LlmLane.P0] = "prod-interactive", [LlmLane.P1] = "prod-interactive", [LlmLane.P2] = "prod-agents", [LlmLane.P3] = "staging", }` | The workspace each lane uses: P0 and P1 `prod-interactive`, P2 `prod-agents`, P3 `staging`. |
| `AutoDev:LlmGateway:InputTokensPerMinute` | `Dictionary<string, long>` | `{ ["prod-interactive"] = 400_000, ["prod-agents"] = 1_400_000, ["staging"] = 50_000, }` | Token-bucket calibration per workspace: input tokens per minute. |
| `AutoDev:LlmGateway:KeyVaultUri` | `Uri?` |  | Key Vault holding one API key per workspace (`claude-api-key-{workspace}`). Required in Production. |
| `AutoDev:LlmGateway:RedisConnectionString` | `string?` |  | Redis for the shared token buckets. Required in Production. |
| `AutoDev:LlmGateway:LocalApiKey` | `string?` |  | Local mode only: a developer API key from user-secrets or the environment, never from appsettings. Without it the gateway forwards no credential. |
| `AutoDev:LlmGateway:DenyAll` | `bool` |  | K3 agent stop: the gateway denies every call (driven by an App Configuration flag through reloadable configuration). |
| `AutoDev:LlmGateway:UseWorkloadIdentityFederation` | `bool` |  | VERIFY(spec §9.1): Workload Identity Federation for the HIPAA-ready organization. Off until confirmed. |

## `AutoDev:LocalKeys:{Purpose}`

Bound to [`LocalKeyOptions`](../src/AutoDev.Edge.Security/Signing/LocalSigningKeys.cs) in `AutoDev.Edge.Security`.

One purpose's entry under Section.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:LocalKeys:{Purpose}:KeyId` | `string?` |  | The published `kid`; defaults to `local-{purpose}`, for example `local-actortoken`. |
| `AutoDev:LocalKeys:{Purpose}:Pkcs8` | `string?` |  | Base64 unencrypted PKCS#8 of the P-256 private key. Only the process that signs with this purpose needs it. |
| `AutoDev:LocalKeys:{Purpose}:PublicKeySpki` | `string?` |  | Base64 DER SubjectPublicKeyInfo of the public key. Derived from Pkcs8 when that is set. |

## `AutoDev:Policy`

Bound to [`PolicyOptions`](../src/AutoDev.Policy/PolicyOptions.cs) in `AutoDev.Policy`.

Options bound from `AutoDev:Policy`.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Policy:PolicyPath` | `string` | (empty) | The mounted `autodev-policy` release directory. |
| `AutoDev:Policy:LocalDirectoryPath` | `string?` |  | Local mode only: a YAML file seeding the fake CODEOWNERS and role directory. |
| `AutoDev:Policy:TrustedKeys` | `Dictionary<string, List<Directory.TrustedKeyOptions>>` (section) | (empty) | Trusted public keys by tenant, snapshotted into every gate. |
| `AutoDev:Policy:TrustedKeys:{key}:{index}:KeyId` | `string` | (empty) |  |
| `AutoDev:Policy:TrustedKeys:{key}:{index}:Purpose` | `KeyPurpose` |  |  |
| `AutoDev:Policy:TrustedKeys:{key}:{index}:PublicKeySpki` | `string` | (empty) | Base64 DER SubjectPublicKeyInfo. |
| `AutoDev:Policy:TrustedKeys:{key}:{index}:NotBefore` | `DateTimeOffset` |  |  |
| `AutoDev:Policy:TrustedKeys:{key}:{index}:NotAfter` | `DateTimeOffset` |  |  |

## `AutoDev:Portal`

Bound to [`PortalOptions`](../src/AutoDev.Portal/PortalOptions.cs) in `AutoDev.Portal`.

Settings of `autodev-portal` (`AutoDev:Portal`, spec Sections 3.1 and 3.2).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Portal:Tenant` | `string` | (empty) | The tenant this portal serves. |
| `AutoDev:Portal:ActorHashKey` | `string?` |  | Base64 HMAC key for actor `idHash` values (kill-switch records, logs; spec Section 7.1). Key Vault in production. |
| `AutoDev:Portal:DevUser` | `DevUserOptions` (section) | (empty) | Local mode only: the identity the labeled development sign-in uses. |
| `AutoDev:Portal:DevUser:Oid` | `string` | `"00000000-0000-0000-0000-00000000d001"` |  |
| `AutoDev:Portal:DevUser:Name` | `string` | `"Local developer"` |  |
| `AutoDev:Portal:DevUser:Roles` | `List<string>` | (empty) | Role names (`ActorRole` values), for example `PlanApprover`, `PlatformOnCall`. |

## `AutoDev:Portal:KillSwitchKey`

Bound to [`SigningKeyOptions`](../src/AutoDev.Edge.Security/Signing/TokenSignerRegistration.cs) in `AutoDev.Edge.Security`.

Settings of one signing key: `{section}:KeyId` (the published `kid`) and `{section}:KeyUri` (Key Vault).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Portal:KillSwitchKey:KeyId` | `string?` |  | The key ID published in TrustedKeys. |
| `AutoDev:Portal:KillSwitchKey:KeyUri` | `Uri?` |  | The versioned Key Vault or Managed HSM key URI (Production). |

## `AutoDev:Portal:Oidc`

Bound to [`PortalIdentityOptions`](../src/AutoDev.Edge.Security/Verification/PortalIdentityOptions.cs) in `AutoDev.Edge.Security`.

Entra OIDC settings of the portal (`AutoDev:Portal:Oidc`, spec Sections 3.2 and 8.5), shared by the portal (sign-in) and the approval signer (ID token verification, step-up).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Portal:Oidc:Authority` | `string?` |  | The Entra authority, for example `https://login.microsoftonline.com/{tenantId}/v2.0`. |
| `AutoDev:Portal:Oidc:ClientId` | `string?` |  | The portal's client ID: the audience of its ID tokens. |
| `AutoDev:Portal:Oidc:ClientSecret` | `string?` |  | The portal's client secret for the code flow (Key Vault in production). TODO(spec §3.1): replace with a managed-identity client assertion (federated credential) so no secret exists. |
| `AutoDev:Portal:Oidc:StepUpAuthContext` | `string` | `"c1"` | The Conditional Access authentication context required for step-up (MFA within 10 min, compliant device). |
| `AutoDev:Portal:Oidc:StepUpMaxAge` | `TimeSpan` | `00:10:00` | How recent the step-up sign-in must be (spec Section 8.4: MFA within 10 min). |
| `AutoDev:Portal:Oidc:LocalDevSigningKey` | `string?` |  | Local mode only: the base64 HMAC key of development ID tokens (user-secrets), shared by the portal and the signer. |

## `AutoDev:Replay:Temporal`

Bound to [`TemporalHostOptions`](../src/AutoDev.Workflows/Hosting/TemporalHostOptions.cs) in `AutoDev.Workflows`.

Temporal connection settings of a worker host, bound from `AutoDev:Temporal` (spec Section 11.5). Secrets (the API key and the payload keys) come from Key Vault in production and user-secrets or environment variables locally; never from appsettings.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Replay:Temporal:Host` | `string` | (empty) | `<namespace>.<account>.tmprl.cloud:7233`, or `localhost:7233` locally. |
| `AutoDev:Replay:Temporal:Namespace` | `string` | (empty) | For example `autodev-ssi-core-prod`. |
| `AutoDev:Replay:Temporal:ApiKey` | `string?` |  | Temporal Cloud API key (secret). When set, TLS is on. |
| `AutoDev:Replay:Temporal:PayloadKeyId` | `string?` |  | The payload codec key that encrypts new payloads. |
| `AutoDev:Replay:Temporal:PayloadKeys` | `Dictionary<string, string>` | (empty) | AES-256 payload keys by ID, base64 (secret). Every listed key can decrypt. |

## `AutoDev:Sandbox`

Bound to [`SandboxOptions`](../src/AutoDev.Sandbox.Controller/SandboxOptions.cs) in `AutoDev.Sandbox.Controller`.

Sandbox controller, `repo-fetcher` and `verify-runner` settings, bound from `AutoDev:Sandbox` (spec Sections 3.1, 3.2 Z4, 9.1 and 10.1). Secrets are never configured here in Production: the run-token key comes from Key Vault and the GitHub read token from the Writer App installation.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Sandbox:Provisioner` | `string?` |  | `Kubernetes`, `Local` or `Fake`; defaults to Kubernetes in Production and Local otherwise. |
| `AutoDev:Sandbox:Namespace` | `string` | `"autodev-sandbox"` | The namespace of sandbox pods (tainted Kata node pool). |
| `AutoDev:Sandbox:Image` | `string?` |  | The `sandboxd` image, pinned by digest (`registry/repo@sha256:...`). |
| `AutoDev:Sandbox:ImageAllowlist` | `List<string>` | (empty) | Signed, registry-scanned image digests that may run (spec Section 9.1); others fail with `ImageNotAllowlisted`. |
| `AutoDev:Sandbox:RuntimeClassName` | `string` | `"kata-vm-isolation"` | The Kata RuntimeClass (AKS Pod Sandboxing). |
| `AutoDev:Sandbox:ServiceAccountName` | `string` | `"autodev-sandbox"` | A service account with no RBAC bindings; its token is never mounted. |
| `AutoDev:Sandbox:PodTemplatePath` | `string?` |  | Optional pod template YAML (scheduling, resources); isolation settings are always forced by code. |
| `AutoDev:Sandbox:SandboxdPort` | `int` | `8443` | The `sandboxd` gRPC port. |
| `AutoDev:Sandbox:MaxLifetime` | `TimeSpan` | `02:00:00` | Single-use pods live at most 2 h (spec Section 3.2 Z4). |
| `AutoDev:Sandbox:ReaperGrace` | `TimeSpan` | `00:15:00` | The reaper deletes labeled pods at expiry plus this grace (spec Section 10.7: timeout plus 15 min). |
| `AutoDev:Sandbox:ReaperInterval` | `TimeSpan` | `00:05:00` | How often the TTL reaper runs. |
| `AutoDev:Sandbox:ReaperEnabled` | `bool` | `true` | Runs the TTL reaper in this process (one controller deployment should). |
| `AutoDev:Sandbox:PodReadyTimeout` | `TimeSpan` | `00:05:00` | How long to wait for a new pod to become ready. |
| `AutoDev:Sandbox:EgressLockTimeout` | `TimeSpan` | `00:01:00` | How long to wait for `Status.egress_locked` after the mirror label is removed. |
| `AutoDev:Sandbox:MirrorProbe` | `string?` |  | `host:port` of the read-only NuGet mirror, probed by `sandboxd` to confirm the egress lock. |
| `AutoDev:Sandbox:MirrorHostname` | `string?` |  | No-DNS mode: the mirror's host name and private IP become a `hostAliases` entry and DNS is disabled. |
| `AutoDev:Sandbox:MirrorIp` | `string?` |  | The mirror's private endpoint IP for no-DNS mode. |
| `AutoDev:Sandbox:TlsCsiAttributes` | `Dictionary<string, string>` | (empty) | cert-manager CSI driver attributes for the pod's server certificate. |
| `AutoDev:Sandbox:ControllerIdentities` | `List<string>` | (empty) | URI SANs of the controller, passed to `sandboxd` (Bind, Materialize, ApplyPatch, Restore). |
| `AutoDev:Sandbox:RunnerIdentities` | `List<string>` | (empty) | URI SANs of the agent-runner and verify-runner deployments, passed to `sandboxd`. |
| `AutoDev:Sandbox:AgentRunnerIdentities` | `List<string>` | (empty) | URI SANs of the agent-runner deployments: the only callers of the internal attempt API (`POST /internal/sandboxes/reacquire`, spec Section 5.4 Resume). |
| `AutoDev:Sandbox:RunnerCaPath` | `string?` |  | CA bundle (PEM) that issues the agent-runner client certificates; the attempt API checks the chain against it. |
| `AutoDev:Sandbox:NodeSelector` | `Dictionary<string, string>` | `{ ["autodev.io/pool"] = "sandbox" }` | Node selector of the tainted sandbox pool. |
| `AutoDev:Sandbox:Cpu` | `string` | `"4"` | CPU per pod (spec Section 10.1: 4 vCPU). |
| `AutoDev:Sandbox:Memory` | `string` | `"16Gi"` | Memory per pod (spec Section 10.1: 16 GiB). |
| `AutoDev:Sandbox:EphemeralStorage` | `string` | `"32Gi"` | Ephemeral storage per pod; covers the workspace, inbox, packages and scratch volumes (30 GiB of size limits). |
| `AutoDev:Sandbox:NuGetConfigMap` | `string?` |  | A ConfigMap holding a `NuGet.config` that points only at the read-only mirror (controller-side restore). |
| `AutoDev:Sandbox:ClientCertificatePath` | `string?` |  | Client certificate (PEM) the controller presents to `sandboxd`. |
| `AutoDev:Sandbox:ClientKeyPath` | `string?` |  | Private key (PEM) of the client certificate. |
| `AutoDev:Sandbox:ServerCaPath` | `string?` |  | CA bundle (PEM) that issues `sandboxd` server certificates. |
| `AutoDev:Sandbox:RunTokenKey` | `string?` |  | Local mode only: the run-token key as base64 (at least 32 bytes), from user-secrets or the environment. |
| `AutoDev:Sandbox:RunTokenKeyVaultUri` | `Uri?` |  | Key Vault holding the shared run-token key (Production). |
| `AutoDev:Sandbox:RunTokenSecretName` | `string` | `"sandbox-run-token-key"` | The Key Vault secret name of the run-token key. |
| `AutoDev:Sandbox:BundleCacheRoot` | `string` | `"/var/cache/autodev/bundles"` | The content-addressed bundle cache (a persistent volume of `repo-fetcher`). |
| `AutoDev:Sandbox:BundleHistoryDays` | `int` | `365` | Bounded history in bundles (spec Section 3.1: `--shallow-since=365.days`). |
| `AutoDev:Sandbox:GitPath` | `string` | `"/usr/bin/git"` | The pinned git binary of `repo-fetcher`. |
| `AutoDev:Sandbox:RepoSource` | `string?` |  | `GitHub` or `Local`; defaults to GitHub in Production and Local otherwise. |
| `AutoDev:Sandbox:LocalRepos` | `Dictionary<string, string>` | (empty) | Local repo source: `owner/name` to a local git repository path. |
| `AutoDev:Sandbox:GitHubProxy` | `Uri?` |  | The egress proxy for `repo-fetcher`'s GitHub traffic. |
| `AutoDev:Sandbox:GitHubApp` | `GitHubAppOptions` (section) | (empty) | The Writer App as `repo-fetcher` uses it (spec Section 3.4 D11): bound from `AutoDev:Sandbox:GitHubApp`, and every token it mints is narrowed to one repository and `contents: read`. Its `BaseAddress` is `autodev-github-proxy` in Production. |
| `AutoDev:Sandbox:GitHubApp:ClientId` | `string` | (empty) | The App's client ID, used as the JWT `iss` claim. |
| `AutoDev:Sandbox:GitHubApp:BaseAddress` | `Uri` | `https://api.github.com/` | Every request goes to this base address: `autodev-github-proxy` in production (Section 3.1), the GitHub API directly only in Local mode. |
| `AutoDev:Sandbox:GitHubApp:SigningKeyId` | `Uri?` |  | The Key Vault key that signs the App JWT (RS256, non-exportable), for example `https://kv-autodev-gh.vault.azure.net/keys/writer-app`. |
| `AutoDev:Sandbox:GitHubApp:PrivateKeyPem` | `string?` |  | Local fallback: the App private key in PEM form, from user-secrets or an environment variable. Refused in Production. |
| `AutoDev:Sandbox:GitHubApp:Installations` | `Dictionary<string, long>` | (empty) | Installation ID per account (target org and bot org), for example `ssi` and `ssi-autodev`. |
| `AutoDev:Sandbox:LocalLauncher` | `string` | `"Process"` | Local provisioner: `Process` (dotnet plus the sandboxd assembly) or `Docker`. |
| `AutoDev:Sandbox:SandboxdAssemblyPath` | `string?` |  | Local provisioner: the built `AutoDev.Sandbox.Daemon.dll`. |
| `AutoDev:Sandbox:LocalImage` | `string?` |  | Local provisioner: the image for the Docker launcher. |
| `AutoDev:Sandbox:LocalRoot` | `string?` |  | Local provisioner: where temp workspaces are created (defaults to the system temp folder). |
| `AutoDev:Sandbox:BuildInfrastructurePaths` | `List<string>` |  | Protected build, test and CI paths restored from the base SHA during verification (spec Sections 5.3 and 9.1). |

## `AutoDev:Sandboxd`

Bound to [`SandboxdOptions`](../src/AutoDev.Sandbox.Daemon/SandboxdOptions.cs) in `AutoDev.Sandbox.Daemon`.

`sandboxd` settings, bound from `AutoDev:Sandboxd` (spec Sections 3.1 and 3.2 Z4). The pod holds no credentials, so nothing here is secret: the TLS key is the pod's own workload certificate.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Sandboxd:SandboxId` | `string` | (empty) | The pod name (downward API). `Bind` and every call must name it. |
| `AutoDev:Sandboxd:WorkspaceRoot` | `string` | `"/workspace"` | The only writable tree for tools (an `emptyDir` on a read-only root filesystem). |
| `AutoDev:Sandboxd:InboxRoot` | `string` | `"/sandbox/inbox"` | Where the controller streams git bundles before `Materialize`. |
| `AutoDev:Sandboxd:ScratchRoot` | `string` | `"/tmp/sandboxd"` | Scratch space: temporary git indexes, TRX files and the empty `HOME`. |
| `AutoDev:Sandboxd:Port` | `int` | `8443` | The gRPC port; 0 picks a free port (tests). |
| `AutoDev:Sandboxd:LocalListenAddress` | `string` | `"127.0.0.1"` | Local mode only: the plain-HTTP/2 listen address (loopback by default; `0.0.0.0` in a local container). |
| `AutoDev:Sandboxd:ToolPaths` | `Dictionary<string, string>` | `{ ["dotnet"] = "/usr/share/dotnet/dotnet", ["git"] = "/usr/bin/git", ["rg"] = "/usr/bin/rg", ["ls"] = "/bin/ls", ["cat"] = "/bin/cat", ["...` | Absolute paths of the allowlisted executables by `argv[0]`. PATH is never searched, so a binary planted in the workspace cannot shadow one of these. |
| `AutoDev:Sandboxd:NuGetPackagesRoot` | `string?` |  | `NUGET_PACKAGES`: the pre-restored package folder (inside the workspace volume). |
| `AutoDev:Sandboxd:RestoreConfigFile` | `string?` |  | A NuGet.config that points only at the read-only mirror, passed to `dotnet restore --configfile`. |
| `AutoDev:Sandboxd:EgressProbe` | `string?` |  | `host:port` of the NuGet mirror. `Status.egress_locked` is true only when a TCP connect to it fails, so the controller can confirm the deny-all lock took effect (spec Section 11.6). |
| `AutoDev:Sandboxd:BuildTarget` | `string?` |  | The solution or project to build and test, relative to the workspace; empty lets `dotnet` pick. |
| `AutoDev:Sandboxd:Tls` | `SandboxdTlsOptions` (section) | (empty) | mTLS settings; required unless `AutoDev:Mode` is Local. |
| `AutoDev:Sandboxd:Tls:CertificatePath` | `string?` |  | PEM server certificate. |
| `AutoDev:Sandboxd:Tls:KeyPath` | `string?` |  | PEM private key of the server certificate. |
| `AutoDev:Sandboxd:Tls:ClientCaPath` | `string?` |  | PEM bundle of the CA that issues controller and runner client certificates. |
| `AutoDev:Sandboxd:Tls:ControllerIdentities` | `List<string>` | (empty) | URI SANs of the sandbox controller (allowed to call Bind, Materialize, ApplyPatch and Restore). |
| `AutoDev:Sandboxd:Tls:RunnerIdentities` | `List<string>` | (empty) | URI SANs of the agent-runner and verify-runner deployments (tool calls only). |

## `AutoDev:Slack`

Bound to [`SlackOptions`](../src/AutoDev.Edge.Security/Verification/SlackOptions.cs) in `AutoDev.Edge.Security`.

Slack app settings shared by ingress and the approval signer (`AutoDev:Slack`, spec Sections 3.2 and 8.5). Secrets come from Key Vault in production and user-secrets locally, never from appsettings. Empty allowlists deny everything.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Slack:SigningSecret` | `string?` |  | The app's signing secret (v0 request signing). |
| `AutoDev:Slack:BotToken` | `string?` |  | The bot token: `users.info` lookups and the synchronous `views.open` comment modal. |
| `AutoDev:Slack:AllowedAppIds` | `List<string>` | (empty) | Allowlisted `api_app_id` values. |
| `AutoDev:Slack:AllowedTeamIds` | `List<string>` | (empty) | Allowlisted workspace IDs (`team.id`). |
| `AutoDev:Slack:AllowedEnterpriseIds` | `List<string>` | (empty) | Allowlisted Enterprise Grid IDs (`enterprise.id`); a request from an allowlisted grid passes the team check. |
| `AutoDev:Slack:OwnAppIds` | `List<string>` | (empty) | Every AutoDev app ID in every environment: their events are always dropped. |
| `AutoDev:Slack:OwnBotIds` | `List<string>` | (empty) | Every AutoDev bot ID and bot user ID in every environment: their events are always dropped. |
| `AutoDev:Slack:AllowedBotIds` | `List<string>` | (empty) | Other bots whose events are accepted; every other bot is dropped. |

## `AutoDev:Teams`

Bound to [`TeamsOptions`](../src/AutoDev.Edge.Security/Verification/TeamsOptions.cs) in `AutoDev.Edge.Security`.

Teams bot settings shared by ingress and the approval signer (`AutoDev:Teams`, spec Sections 3.1 and 8.5).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Teams:AppId` | `string?` |  | The bot's Microsoft App ID: the required token audience. |
| `AutoDev:Teams:MetadataUrl` | `string` | `DefaultMetadataUrl` | The OpenID metadata URL (signing keys and their endorsements). |
| `AutoDev:Teams:Issuers` | `List<string>` | (empty) | Accepted issuers; empty means DefaultIssuer. VERIFY(spec §3.1): a single-tenant Azure Bot (managed identity) may receive tokens issued by `https://sts.windows.net/{tenantId}/` or `https://login.microsoftonline.com/{tenantId}/v2.0`; add them here once confirmed. |
| `AutoDev:Teams:AllowedTenantIds` | `List<string>` | (empty) | The Example organization tenant(s): `channelData.tenant.id` must be one of these. |
| `AutoDev:Teams:RequireEndorsement` | `bool` | `true` | Require the signing key's `endorsements` to contain the activity's `channelId`. VERIFY(spec §8.5): Bot Framework documents endorsements on its metadata keys; keep this on unless the metadata stops publishing them. |

## `AutoDev:Temporal`

2 options classes bind this section, each in its own hosts. Set the keys every host that loads the section needs; keys one class does not know are ignored by it.

### `TemporalClientSettings` (AutoDev.Edge.Security)

Bound to [`TemporalClientSettings`](../src/AutoDev.Edge.Security/Temporal/TemporalClientRegistration.cs) in `AutoDev.Edge.Security`.

Temporal client settings of the edge (`AutoDev:Temporal`, spec Sections 3.1 and 11.5).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Temporal:Address` | `string` | `"localhost:7233"` |  |
| `AutoDev:Temporal:Namespace` | `string` | `"default"` | One namespace per tenant and environment. |
| `AutoDev:Temporal:ApiKey` | `string?` |  | Temporal Cloud API key (Key Vault in production). |
| `AutoDev:Temporal:UseTls` | `bool` |  | Use TLS (always with Temporal Cloud). |
| `AutoDev:Temporal:PayloadKeys` | `Dictionary<string, string>` | (empty) | Payload codec keys: key ID to base64 AES-256 key (Key Vault in production; absent in Local mode). |
| `AutoDev:Temporal:CurrentPayloadKeyId` | `string?` |  | The key ID that encrypts new payloads. |

### `TemporalHostOptions` (AutoDev.Workflows)

Bound to [`TemporalHostOptions`](../src/AutoDev.Workflows/Hosting/TemporalHostOptions.cs) in `AutoDev.Workflows`.

Temporal connection settings of a worker host, bound from `AutoDev:Temporal` (spec Section 11.5). Secrets (the API key and the payload keys) come from Key Vault in production and user-secrets or environment variables locally; never from appsettings.

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Temporal:Host` | `string` | (empty) | `<namespace>.<account>.tmprl.cloud:7233`, or `localhost:7233` locally. |
| `AutoDev:Temporal:Namespace` | `string` | (empty) | For example `autodev-ssi-core-prod`. |
| `AutoDev:Temporal:ApiKey` | `string?` |  | Temporal Cloud API key (secret). When set, TLS is on. |
| `AutoDev:Temporal:PayloadKeyId` | `string?` |  | The payload codec key that encrypts new payloads. |
| `AutoDev:Temporal:PayloadKeys` | `Dictionary<string, string>` | (empty) | AES-256 payload keys by ID, base64 (secret). Every listed key can decrypt. |

## `AutoDev:WorkContext`

Bound to [`WorkContextOptions`](../src/AutoDev.Activities.Integrations/WorkContext/WorkContextOptions.cs) in `AutoDev.Activities.Integrations`.

Options bound from `AutoDev:WorkContext` (spec Sections 2.3 rows 8 and 22a).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:WorkContext:JiraProjects` | `Dictionary<string, string>` | (empty) | The Jira project per repo (`owner/name`), from the service catalog. |
| `AutoDev:WorkContext:DefaultJiraProject` | `string?` |  | The Jira project searched when the repo is not known yet. |
| `AutoDev:WorkContext:BotOrg` | `string` | (empty) | The bot organization, whose PRs belong to AutoDev cases. |

## `AutoDev:Worker`

Bound to [`WorkerOptions`](../src/AutoDev.Hosts.Workers/WorkerOptions.cs) in `AutoDev.Hosts.Workers`.

Host settings bound from `AutoDev:Worker`. The roles themselves are read by FromConfiguration. No secrets: the attempt API's certificate is a mounted PEM file (cert-manager CSI driver in Production).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Worker:MaxConcurrentActivities` | `int?` |  | Overrides every hosted role's activity slots (spec Section 10.1 sets the defaults). |
| `AutoDev:Worker:HealthPort` | `int` | `8080` | Production sandbox role: the plain-HTTP port for `/healthz`, `/readyz` and nothing else. |
| `AutoDev:Worker:AttemptApi` | `AttemptApiListenerOptions` (section) | (empty) | The sandbox role's internal attempt API listener (spec Section 5.4 Resume). |
| `AutoDev:Worker:AttemptApi:Port` | `int` | `8443` | The HTTPS port; only the agent-runner pods may reach it (ingress policy in `deploy/`). |
| `AutoDev:Worker:AttemptApi:CertificatePemPath` | `string?` |  | The server certificate (PEM), reloaded when the file changes. |
| `AutoDev:Worker:AttemptApi:KeyPemPath` | `string?` |  | The server certificate's private key (PEM). |

## `AutoDev:Worker:Roles`

Bound to [`WorkerRoles`](../src/AutoDev.Hosts.Workers/WorkerRoles.cs) in `AutoDev.Hosts.Workers`.

The eight worker roles, selected by `AutoDev:Worker:Roles` (a comma-separated value or a list). In Production each Kubernetes deployment runs exactly one role, so each pod holds only that pool's credentials (spec Sections 3.1 and 3.2).

| Key | Type | Default | Description |
|---|---|---|---|
| `AutoDev:Worker:Roles` | see the class |  | The eight worker roles, selected by `AutoDev:Worker:Roles` (a comma-separated value or a list). In Production each Kubernetes deployment runs exactly one role, so each pod holds only that pool's credentials (spec Sections 3.1 and 3.2). |
