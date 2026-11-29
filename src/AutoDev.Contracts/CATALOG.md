# AutoDev contract catalog

The contract surface the groups build against: workflows, activities, signed messages, errors and stores.
`AutoDev.Contracts`, `AutoDev.Observability`, `AutoDev.Data` and `src/protos` are frozen outside the contract stage; in
phase 3 only stage S2 edits them (G1 may still add members with defaults to `Cases/CaseSnapshot.cs` and
`Cases/CaseStatus.cs`). Phase 3 changes are described where they belong; section 9 lists the record members it added.
Section 10 lists the review-fix contract changes (stage R1, 2026-11-28).

The activity table below is generated from the interfaces and checked by
`tests/AutoDev.Contracts.Tests/Catalog/CatalogMarkdownTests.cs`. After an additive contract change, run the tests with
`AUTODEV_UPDATE_CATALOG=1` to rewrite it.

## 1. How activities are declared, implemented and called

Verified on Temporalio 1.22.0 against the time-skipping test server (`Temporal/InterfaceActivityTests.cs`).

- **Declare.** Each area is one interface in `AutoDev.Contracts.Activities`, marked
  `[ActivityInterface(taskQueue, implementedBy)]`. Every method carries `[Activity(ActivityNames.X)]` and
  `[ActivityPolicy(optionsName, idempotency)]`, takes exactly one input record and returns a record (or `Task`).
- **Implement.** A class implements the interface. It does **not** repeat `[Activity]` attributes.
- **Register by the interface type**, so Temporal reads the attributes from the interface:
  - hosted worker (DI): `services.AddScoped<IChatActivities, ChatActivities>();` then
    `builder.ApplyTemporalActivities<IChatActivities>();` (`Temporalio.Extensions.Hosting`);
  - plain worker or tests: `new TemporalWorkerOptions(queue).AddAllActivities(typeof(IChatActivities), instance)`.
  - Do **not** use `AddScopedActivities<ChatActivities>()` or `AddAllActivities(instance)`: they scan the class, which
    has no `[Activity]` attributes, and fail with "No activities found".
- **Call** from a workflow through the interface, with options from the catalog:

  ```csharp
  DriftCheckRequest request = new(pin, scope);                       // build arguments in locals (expression trees)
  DriftResult drift = await Workflow.ExecuteActivityAsync(
      (IRepoActivities a) => a.CheckBaseDriftAsync(request), ActivityOptionsCatalog.Integrations);
  ```

  `ActivityCatalog.OptionsFor(ActivityNames.X)` returns the default options of any activity.
  `ActivityOptionsCatalog.X` returns a fresh instance each time, so `options.WithinDeadline(remaining)` (phase soft
  deadline, Section 4.2) and `options.WithFairness(tenant, lob)` (Section 10.2) never mutate shared state.
- **Business outcomes are return values.** Throw `ApplicationFailureException(message, errorType: ErrorTypes.X)` only
  for faults; messages carry type names only.

## 2. Task queues

| Queue | Constant | Runs |
|---|---|---|
| `autodev.orchestration` | `TaskQueues.Orchestration` | `CaseWorkflow`, `HumanGateWorkflow`, `RepoCoordinatorWorkflow` |
| `autodev.phases` | `TaskQueues.Phases` | the 7 phase workflows and the ops workflows |
| `autodev.integrations` | `TaskQueues.Integrations` | chat, Jira, ingest and DLP, artifacts, ledger, repo lease and drift, work context, policy, control, ops |
| `autodev.github-write` | `TaskQueues.GitHubWrite` | GitHub writes and `FetchPrState` |
| `autodev.llm` | `TaskQueues.Llm` | `RunLlmStep` |
| `autodev.agents.explore` | `TaskQueues.AgentsExplore` | Investigator, ImpactAnalyst, Reproducer |
| `autodev.agents.implement` | `TaskQueues.AgentsImplement` | Implementer |
| `autodev.sandbox` | `TaskQueues.Sandbox` | sandbox life cycle, `PinRepo`, `BuildRepoMap`, `ValidateEvidence`, `ExtractChangeset` |
| `autodev.verify` | `TaskQueues.Verify` | `ConfirmRepro`, `RunVerification`, `ValidateChangeset` |
| `autodev.finops` | `TaskQueues.FinOps` | cost reconciliation, Claude key rotation |

`TaskQueues.ForAgent(AgentKind)` gives the per-agent queue of the Section 12.1 table.

## 3. Workflows

Type names are in `WorkflowTypes`; message names in `WorkflowMessages`. Every child sets `ParentClosePolicy`
explicitly and carries no `RetryPolicy`. Phases and gates are Pinned; `CaseWorkflow` and `RepoCoordinatorWorkflow` are
AutoUpgrade with `Workflow.Patched`.

### 3.1 `CaseWorkflow`

- **ID:** `WorkflowIds.Case(caseId)` = `case/{caseId}`; started by the dispatcher with update-with-start,
  `WorkflowIdReusePolicy.RejectDuplicate`, `IdConflictPolicy.UseExisting`, update ID = inbox ID.
- **Queue:** `autodev.orchestration`.
- **Input -> output:** `CaseStart` -> `CaseOutcome`. After continue-as-new, `CaseStart.Snapshot` carries `CaseSnapshot`
  (versioned; `Upcast()`). Build state in a `[WorkflowInit]` constructor with the run method's parameter.
- **Updates** (every state-changing one checks a `VerifiedActor` token in its validator):

  | Name | Argument | Result | Validator checks |
  |---|---|---|---|
  | `RegisterMessage` | `InboundMessage` (dispatcher envelope, `SignalEnvelope` key) | `CaseAck` | case open, thread matches, envelope valid |
  | `RerunPhase` | `RerunPhaseRequest` | (none) | token for `case.rerun` bound to `case/{caseId}`, operator role, state |
  | `TakeOver` | `CaseCommand` | (none) | token for `case.takeover`; requester, case owner or eligible approver |
  | `Cancel` | `CaseCommand` | (none) | token for `case.cancel`; requester, case owner or eligible approver |
  | `AdjustBudget` | `AdjustBudgetRequest` | (none) | decision tokens for `gate.decide` on that BudgetExtension gate; CO up to 2x tier cap, EM above |
  | `Resume` | `ResumeRequest` | (none) | `ResumeRules.Satisfied(req, level, pauseCommandId, keys, now)`: K2+ needs distinct APO and SEC |

- **Signals** (state-changing ones carry a `SignedEnvelope`; unsigned ones are dropped and logged with
  `LogEvents.Shared.SecurityEventDropped`):

  | Name | Argument | Signed by (key purpose) |
  |---|---|---|
  | `PrEvent` | `PrEvent` | dispatcher (`SignalEnvelope`) |
  | `CiEvent` | `CiEvent` | dispatcher (`SignalEnvelope`) |
  | `RepoLeaseGranted` | `RepoLease` | `SignLeaseGrant` activity (`LeaseSignal`) |
  | `LeaseLost` | `LeaseLost` | `SignLeaseLost` activity (`LeaseSignal`) |
  | `Pause` | `PauseCommand` | kill-switch tooling (`KillSwitch`); `cmd.VerifySignature(keys, Workflow.UtcNow)` |
  | `Nudge` | `Nudge` | unsigned hint; re-check with `GetControlState` before acting |

- **Query:** `GetStatus` -> `CaseStatus`.
- **Trusted keys:** load them with `GetTrustedKeys` (never from `CaseStart`, which the dispatcher writes) and carry
  them in the snapshot. Messages that arrive before the keys are loaded (the first `RegisterMessage`) must be verified
  once they are.
- **Search attributes:** `AutoDevSearchAttributes.CaseId`, `State`, `StateEnteredAt`, `NotificationDebt`,
  `ParkReason`, `Tenant`.

### 3.2 `HumanGateWorkflow`

- **ID:** `WorkflowIds.Gate(caseId, n)` = `case/{caseId}/gate/{n}`. **Queue:** `autodev.orchestration`. Pinned; lifetime
  under 7 days (`GateSpec.EffectiveExpiry()`).
- **Input -> output:** `GateSpec` (from `SnapshotGateSpec`) -> `GateResult`.
- **Updates:** `SubmitDecision(GateDecisionRequest)` -> `GateStatus` (update ID
  `IdempotencyKeys.GateDecisionUpdateId(gateId, actorOid, nonce)`; token `gate.decide` bound to the gate ID, nonce and
  decision with `VerifiedActorToken.TryVerifyDecision(token, keys, now, gateId, nonce, decision, ...)`, so a token whose
  `dec` claim is missing or differs is rejected with `TokenRejection.WrongDecision`; card copy in `gate.cards[]`, step-up
  when `RequiresStepUp`); `Withdraw(GateCommand)`; `Reassign(ReassignRequest)`
  (`spec.Reassigned(added, Workflow.NewGuid())`, then `RecordGateReassigned`).
- **Signal:** `SubmitAnswer(InboxRef)`. **Query:** `GetGate` -> `GateView`.

### 3.3 `RepoCoordinatorWorkflow`

- **ID:** `WorkflowIds.RepoCoordinator(repo)` = `repo/{owner}/{name}`; signal-with-start from `RequestRepoLease`.
  **Queue:** `autodev.orchestration`. AutoUpgrade; continue-as-new every 500 grants with `RepoCoordinatorState`.
- **Input:** `RepoCoordinatorState` (`RepoCoordinatorState.Empty(repo)` on first start).
- **Signals:** `Acquire(LeaseAcquire)`, `Release(LeaseRelease)`, `Renew(string leaseId)`, `DropClaim(string caseWorkflowId)`.
- **Query:** `GetLeases` -> `RepoLeaseView`.
- **Rules:** at most 3 leases per repo, no overlapping path sets, TTL 6 h, renewal every 30 min
  (`RepoCoordinatorState` constants). Grants and losses go to cases as signed `RepoLeaseGranted` / `LeaseLost`.

### 3.4 Phase workflows (`autodev.phases`, Pinned, `ParentClosePolicy.RequestCancel`)

Each is `Task<TOutcome> RunAsync(PhaseInput input)`. The ID is `input.WorkflowId()` =
`WorkflowIds.Phase(caseId, phase, attempt, infraRerun)`; the execution timeout is `phase.HardTimeout()` (soft deadline
plus 15 min); at `input.Budget.SoftDeadline` the phase returns its `Incomplete` variant. Artifacts go to
`input.Scope()`.

| Workflow | ID | Output (variants) |
|---|---|---|
| `IntakeWorkflow` | `case/{caseId}/intake/a{n}` | `IntakeOutcome`: Ready, NeedsClarification, Duplicate, OutOfScope, Incomplete |
| `InvestigationWorkflow` | `case/{caseId}/investigate/a{n}` | `InvestigationOutcome`: Diagnosed, ImpactAnalyzed, NotLocalized, BudgetExhausted, Refused, InjectionSuspected, Incomplete |
| `PlanningWorkflow` | `case/{caseId}/plan/v{n}` | `PlanningOutcome`: ProposalReady, BlockingCritique, Refused, DlpBlocked, Incomplete |
| `ImplementationWorkflow` | `case/{caseId}/implement/a{k}` | `ImplOutcome`: Done, ScopeChangeRequested, Blocked, BudgetExhausted, Refused, InjectionSuspected, Incomplete |
| `VerificationWorkflow` | `case/{caseId}/verify/a{k}` | `VerifyOutcome`: Pass, Fail, ScopeViolation, Incomplete |
| `PublishWorkflow` | `case/{caseId}/publish/a{k}` | `PrPublication`: Opened, Updated, HeadMismatch, BaseConflict, DlpBlocked, Incomplete |
| `LearningWorkflow` | `case/{caseId}/learn/a1` (`ParentClosePolicy.Abandon`) | `LearningOutcome`: Done, Incomplete |

Outcomes are records with a `Kind` enum plus fields (no polymorphism), so they round-trip through
`DataConverter.Default`; `IntakeOutcome` has factories per variant. `PhaseParameters` also carries the intake inputs
`InboxRefs`, `Channel` and `Synthetic`, so Intake no longer needs the case to run its I/O. Infrastructure faults come back to the parent as
`ChildWorkflowFailureException`; `FailureClassifier.RootErrorType(e)` and `ParkReasonFor(e)` map them.

### 3.5 Operations workflows (`autodev.phases`, Temporal Schedules)

Schedule IDs are in `WorkflowIds.Schedules`. Their activities are in `IOpsActivities`, `IFinOpsActivities` and
`IControlActivities`.

| Workflow | Schedule | Main activities |
|---|---|---|
| `OpsSweeperWorkflow` | every 5 min | `FindCasesNeedingAttention`, then `Nudge` signals; hourly `AnchorLedger` and daily `VerifyLedgerChain` (spec 8.8 names no workflow for them) |
| `SyntheticProbeWorkflow` | every 30 min | `RunSyntheticProbe` |
| `OutcomeSweepWorkflow` | daily | `CollectOutcomeMetrics` |
| `OutboundPhiSweepWorkflow` | nightly | `SweepOutboundPhi` |
| `CostReconciliationWorkflow` | daily per tenant | `FetchClaudeCostReport`, `ReconcileCostLedger` (on `autodev.finops`) |
| `RetentionWorkflow` | daily | `ApplyRetention` |

`PhaseReplayWorkflow` and `EvalSuiteWorkflow` run in other namespaces and have no contracts here yet.

## 4. Activities

<!-- BEGIN GENERATED ACTIVITY TABLE -->
| Activity | Interface | Task queue | Input -> output | Options | Idempotency | Implemented by |
|---|---|---|---|---|---|---|
| `WriteManifest` | `IArtifactActivities` | `autodev.integrations` | `AttemptManifestRequest` -> `ArtifactRef` | `ArtifactIo` | one manifest per attempt folder; write-once | G2 integrations |
| `WriteGateDecision` | `IArtifactActivities` | `autodev.integrations` | `GateDecisionRecord` -> `ArtifactRef` | `ArtifactIo` | content-addressed; WORM | G2 integrations |
| `BuildEscalationPackage` | `IArtifactActivities` | `autodev.integrations` | `EscalationPackageRequest` -> `ArtifactRef` | `ArtifactIo` | content-addressed | G2 integrations |
| `MarkSuperseded` | `IArtifactActivities` | `autodev.integrations` | `SupersedeRequest` -> `(none)` | `ArtifactIo` | setting the same supersededBy again is a no-op | G2 integrations |
| `RenderProvenance` | `IArtifactActivities` | `autodev.integrations` | `ProvenanceRequest` -> `ArtifactRef` | `ArtifactIo` | deterministic for the request; content-addressed | G2 integrations |
| `ReadArtifactFacts` | `IArtifactFactsActivities` | `autodev.integrations` | `ArtifactFactsRequest` -> `ArtifactFacts` | `ArtifactIo` | read-only; deterministic for (artifact sha256, option, pin) | G2 integrations |
| `ValidateChangeset` | `IChangesetValidationActivities` | `autodev.verify` | `ChangesetValidationRequest` -> `ChangesetValidation` | `ChangesetValidation` | deterministic for (changeset sha256, scope) | G3 model |
| `PostCaseCard` | `IChatActivities` | `autodev.integrations` | `CaseCard` -> `ChatMessageRef` | `Chat` | (caseId, cardType) maps to the stored message reference | G2 integrations |
| `UpdateCaseCard` | `IChatActivities` | `autodev.integrations` | `CaseCard` -> `ChatMessageRef` | `Chat` | edit in place by (caseId, cardType); ChatDetached at close-out | G2 integrations |
| `PostThreadMessage` | `IChatActivities` | `autodev.integrations` | `ThreadMessageRequest` -> `ChatMessageRef` | `Chat` | (caseId, eventKey) maps to the stored message reference | G2 integrations |
| `PostGateCard` | `IChatActivities` | `autodev.integrations` | `GateSpec` -> `GateCardDelivery` | `GateCard` | (gateId, nonce, channel) maps to the recorded copy | G2 integrations |
| `PostReminder` | `IChatActivities` | `autodev.integrations` | `GateReminderRequest` -> `ChatMessageRef` | `Chat` | (gateId, rungIndex) | G2 integrations |
| `UpdateGateCard` | `IChatActivities` | `autodev.integrations` | `GateCardUpdate` -> `(none)` | `ChatDetached` | edit each recorded copy in place | G2 integrations |
| `PostPrivateNotice` | `IChatActivities` | `autodev.integrations` | `PrivateNoticeRequest` -> `ChatMessageRef` | `Chat` | (caseId, eventKey, recipient) | G2 integrations |
| `PostDirectMessage` | `IChatActivities` | `autodev.integrations` | `DirectMessageRequest` -> `ChatMessageRef` | `Chat` | (caseId, eventKey, recipient) | G2 integrations |
| `PostOpsNotice` | `IChatActivities` | `autodev.integrations` | `OpsNoticeRequest` -> `ChatMessageRef` | `Chat` | (caseId, eventKey) | G2 integrations |
| `RenderProposal` | `IChatActivities` | `autodev.integrations` | `RenderProposalRequest` -> `ProposalRendering` | `ArtifactIo` | content-addressed output | G2 integrations |
| `GetControlState` | `IControlActivities` | `autodev.integrations` | `ControlStateRequest` -> `ControlState` | `Integrations` | read-only | G2 integrations |
| `GetTrustedKeys` | `IControlActivities` | `autodev.integrations` | `TrustedKeysRequest` -> `TrustedKeys` | `Integrations` | read-only | G2 integrations |
| `GetCaseBudget` | `IControlActivities` | `autodev.integrations` | `CaseBudgetRequest` -> `CaseBudget` | `Integrations` | read-only | G2 integrations |
| `AdjustCaseBudget` | `IControlActivities` | `autodev.integrations` | `CaseBudgetAdjustment` -> `CaseBudget` | `Integrations` | event key; re-applying the same adjustment is a no-op | G2 integrations |
| `RecordGuardrailEvent` | `IControlActivities` | `autodev.integrations` | `GuardrailEventRequest` -> `GuardrailVerdict` | `Integrations` | event key counted once | G2 integrations |
| `RunInvestigatorAgent` | `IExploreAgentActivities` | `autodev.agents.explore` | `AgentRunInput` -> `AgentRunResult` | `InvestigatorAgent` | heartbeat details point at the last checkpoint; checkpoints If-Match (agentRunId, attempt, turn) | G3 model |
| `RunImpactAnalystAgent` | `IExploreAgentActivities` | `autodev.agents.explore` | `AgentRunInput` -> `AgentRunResult` | `ImpactAnalystAgent` | heartbeat details point at the last checkpoint; checkpoints If-Match (agentRunId, attempt, turn) | G3 model |
| `RunReproducerAgent` | `IExploreAgentActivities` | `autodev.agents.explore` | `AgentRunInput` -> `AgentRunResult` | `ReproducerAgent` | heartbeat details point at the last checkpoint; checkpoints If-Match (agentRunId, attempt, turn) | G3 model |
| `FetchClaudeCostReport` | `IFinOpsActivities` | `autodev.finops` | `CostReportRequest` -> `CostReport` | `FinOps` | read-only | G2 integrations |
| `ReconcileCostLedger` | `IFinOpsActivities` | `autodev.finops` | `CostReconciliationRequest` -> `CostReconciliation` | `FinOps` | (tenant, day) reconciled once; corrections keyed by entry | G2 integrations |
| `RotateClaudeApiKey` | `IFinOpsActivities` | `autodev.finops` | `KeyRotationRequest` -> `KeyRotationResult` | `FinOps` | (tenant, workspace, rotation window) | G2 integrations |
| `FetchPrState` | `IGitHubActivities` | `autodev.github-write` | `PrRef` -> `PrState` | `GitHub` | read-only (ETag) | G2 integrations |
| `CreateBranchAndCommit` | `IGitHubActivities` | `autodev.github-write` | `CommitRequest` -> `CommitResult` | `GitHubPublish` | branch autodev/{caseId}/v{planVersion}; tree SHA compared before commit; recorded parent | G2 integrations |
| `OpenDraftPullRequest` | `IGitHubActivities` | `autodev.github-write` | `OpenPrRequest` -> `PrRef` | `GitHubPublish` | lookup by head {forkOwner}:{branch} before create | G2 integrations |
| `UpdatePullRequest` | `IGitHubActivities` | `autodev.github-write` | `PrUpdateRequest` -> `(none)` | `GitHub` | PATCH of title and body is idempotent | G2 integrations |
| `RequestReviewers` | `IGitHubActivities` | `autodev.github-write` | `ReviewerRequest` -> `ReviewerResult` | `GitHub` | requesting an already requested reviewer is a no-op | G2 integrations |
| `PostPrComment` | `IGitHubActivities` | `autodev.github-write` | `PrCommentRequest` -> `PrCommentRef` | `GitHub` | marker <!-- autodev:{caseId}:{eventKey} --> searched first | G2 integrations |
| `AddPrLabels` | `IGitHubActivities` | `autodev.github-write` | `PrLabelRequest` -> `(none)` | `GitHub` | adding an existing label is a no-op | G2 integrations |
| `RequestCiRerun` | `IGitHubActivities` | `autodev.github-write` | `CiRerunRequest` -> `PrCommentRef` | `GitHub` | marker <!-- autodev:{caseId}:ci-rerun:{runId} --> searched first | G2 integrations |
| `RunImplementerAgent` | `IImplementAgentActivities` | `autodev.agents.implement` | `AgentRunInput` -> `AgentRunResult` | `ImplementerAgent` | heartbeat details point at the last checkpoint; checkpoints If-Match (agentRunId, attempt, turn) | G3 model |
| `StoreRawMessage` | `IIngestActivities` | `autodev.integrations` | `StoreRawMessageRequest` -> `ArtifactRef` | `ArtifactIo` | content-addressed by bodySha256 | G2 integrations |
| `RedactAndScan` | `IIngestActivities` | `autodev.integrations` | `RedactionRequest` -> `RedactionResult` | `Redaction` | content-addressed by the raw artifact sha256 | G2 integrations |
| `IngestHumanText` | `IIngestActivities` | `autodev.integrations` | `IngestHumanTextRequest` -> `RedactionResult` | `Redaction` | content-addressed by bodySha256 | G2 integrations |
| `ScanOutbound` | `IIngestActivities` | `autodev.integrations` | `OutboundScanRequest` -> `DlpResult` | `Redaction` | (caseId, target, content sha256) | G2 integrations |
| `CreateOrLinkJiraIssue` | `IJiraActivities` | `autodev.integrations` | `JiraIssueRequest` -> `JiraLink` | `Jira` | label AD-yyyy-nnnnnn searched before create | G2 integrations |
| `TransitionJiraIssue` | `IJiraActivities` | `autodev.integrations` | `JiraTransitionRequest` -> `(none)` | `Jira` | no-op when already in the target status | G2 integrations |
| `AssignJiraIssue` | `IJiraActivities` | `autodev.integrations` | `JiraAssignRequest` -> `(none)` | `Jira` | no-op when already assigned | G2 integrations |
| `CommentJiraIssue` | `IJiraActivities` | `autodev.integrations` | `JiraCommentRequest` -> `(none)` | `Jira` | comment carries the event key and is searched first | G2 integrations |
| `OpenPrivacyTicket` | `IJiraActivities` | `autodev.integrations` | `PrivacyTicketRequest` -> `TicketRef` | `Jira` | (caseId, kind, eventKey) | G2 integrations |
| `AppendLedgerEvent` | `ILedgerActivities` | `autodev.integrations` | `LedgerEventInput` -> `LedgerReceipt` | `ArtifactIo` | event key unique per tenant chain | G2 integrations |
| `RecordGateReassigned` | `ILedgerActivities` | `autodev.integrations` | `GateSpec` -> `LedgerReceipt` | `Integrations` | event key gate:{gateId}:reassigned:{nonce} | G2 integrations |
| `RecordCaseTransition` | `ILedgerActivities` | `autodev.integrations` | `CaseTransitionRecord` -> `LedgerReceipt` | `ArtifactIo` | event key unique per tenant chain | G2 integrations |
| `RunLlmStep` | `ILlmStepActivities` | `autodev.llm` | `LlmStepInput` -> `LlmStepResult` | `LlmStep` | {caseId}:{phase}:a{attempt}:{step}:{inputSha256} maps to the stored artifact | G3 model |
| `FindCasesNeedingAttention` | `IOpsActivities` | `autodev.integrations` | `SweepRequest` -> `SweepResult` | `OpsBatch` | read-only | G2 integrations |
| `SweepOutboundPhi` | `IOpsActivities` | `autodev.integrations` | `PhiSweepRequest` -> `PhiSweepResult` | `OpsBatch` | (tenant, window) scanned idempotently; incidents keyed by message | G2 integrations |
| `ApplyRetention` | `IOpsActivities` | `autodev.integrations` | `RetentionRequest` -> `RetentionReport` | `OpsBatch` | deleting a deleted blob is a no-op | G2 integrations |
| `RunSyntheticProbe` | `IOpsActivities` | `autodev.integrations` | `ProbeRequest` -> `ProbeResult` | `OpsBatch` | probe ID; probe rows carry synthetic=true | G2 integrations |
| `AnchorLedger` | `IOpsActivities` | `autodev.integrations` | `LedgerAnchorRequest` -> `LedgerAnchorResult` | `ArtifactIo` | one anchor blob per tenant and hour; write-once | G2 integrations |
| `VerifyLedgerChain` | `IOpsActivities` | `autodev.integrations` | `LedgerVerifyRequest` -> `LedgerVerification` | `OpsBatch` | read-only | G2 integrations |
| `CollectOutcomeMetrics` | `IOpsActivities` | `autodev.integrations` | `OutcomeSweepRequest` -> `OutcomeSweepResult` | `OpsBatch` | (tenant, day) | G2 integrations |
| `EvaluateRoutingPolicy` | `IPolicyActivities` | `autodev.integrations` | `RoutingPolicyRequest` -> `RoutingDecision` | `Integrations` | deterministic for (brief, policy version) | G3 model |
| `EvaluateRiskPolicy` | `IPolicyActivities` | `autodev.integrations` | `RiskPolicyRequest` -> `RiskDecision` | `Integrations` | deterministic for (target, policy version) | G3 model |
| `SnapshotEligibleApprovers` | `IPolicyActivities` | `autodev.integrations` | `ApproverSnapshotRequest` -> `ApproverSnapshot` | `Integrations` | read-only snapshot | G3 model |
| `SnapshotGateSpec` | `IPolicyActivities` | `autodev.integrations` | `GateSpecRequest` -> `GateSpec` | `Integrations` | read-only snapshot; nonce supplied by the workflow | G3 model |
| `RequestRepoLease` | `IRepoActivities` | `autodev.integrations` | `LeaseRequest` -> `(none)` | `LeaseRequest` | lease ID {caseId}:{attempt}; the coordinator ignores a repeated Acquire | G2 integrations |
| `ReleaseRepoLease` | `IRepoActivities` | `autodev.integrations` | `LeaseRelease` -> `(none)` | `Integrations` | releasing an unknown or released lease is a no-op | G2 integrations |
| `CheckBaseDrift` | `IRepoActivities` | `autodev.integrations` | `DriftCheckRequest` -> `DriftResult` | `Integrations` | read-only | G2 integrations |
| `CheckRepoLease` | `IRepoActivities` | `autodev.integrations` | `LeaseValidityRequest` -> `LeaseValidity` | `Integrations` | read-only | G2 integrations |
| `SignLeaseGrant` | `IRepoActivities` | `autodev.integrations` | `RepoLease` -> `RepoLease` | `Integrations` | pure signature; no side effect | G2 integrations |
| `SignLeaseLost` | `IRepoActivities` | `autodev.integrations` | `LeaseLost` -> `LeaseLost` | `Integrations` | pure signature; no side effect | G2 integrations |
| `AcquireSandbox` | `ISandboxActivities` | `autodev.sandbox` | `SandboxRequest` -> `SandboxLease` | `SandboxAcquire` | (runId, attempt) maps to the leased pod | G5 sandbox |
| `ReleaseSandbox` | `ISandboxActivities` | `autodev.sandbox` | `SandboxReleaseRequest` -> `(none)` | `Sandbox` | releasing a destroyed pod is a no-op | G5 sandbox |
| `PinRepo` | `ISandboxActivities` | `autodev.sandbox` | `PinRepoRequest` -> `RepoPin` | `RepoFetch` | bundle cache keyed by (repo, sha) | G5 sandbox |
| `BuildRepoMap` | `ISandboxActivities` | `autodev.sandbox` | `RepoMapRequest` -> `ArtifactRef` | `RepoFetch` | cached per SHA | G5 sandbox |
| `ValidateEvidence` | `ISandboxActivities` | `autodev.sandbox` | `EvidenceValidationRequest` -> `EvidenceValidation` | `SandboxWork` | deterministic for (report, sha) | G5 sandbox |
| `ExtractChangeset` | `ISandboxActivities` | `autodev.sandbox` | `ChangesetExtractionRequest` -> `ChangesetExtraction` | `SandboxWork` | content-addressed diff | G5 sandbox |
| `ConfirmRepro` | `IVerifyActivities` | `autodev.verify` | `ReproConfirmRequest` -> `ReproConfirmation` | `VerificationRun` | deterministic for (patch, sha); result content-addressed | G5 sandbox |
| `RunVerification` | `IVerifyActivities` | `autodev.verify` | `VerificationRequest` -> `VerificationResult` | `VerificationRun` | report content-addressed | G5 sandbox |
| `SearchDuplicateCandidates` | `IWorkContextActivities` | `autodev.integrations` | `DuplicateSearchRequest` -> `DuplicateCandidates` | `Integrations` | read-only; candidates artifact content-addressed | G2 integrations |
| `FindOverlappingWork` | `IWorkContextActivities` | `autodev.integrations` | `OverlapRequest` -> `OverlapReport` | `Integrations` | read-only; report content-addressed | G2 integrations |
| `CollectReviewComments` | `IWorkContextActivities` | `autodev.integrations` | `ReviewCommentsRequest` -> `ReviewComments` | `Redaction` | comment re-read by ID; body hash pinned | G2 integrations |
| `BuildRevisionRequest` | `IWorkContextActivities` | `autodev.integrations` | `RevisionBuildRequest` -> `RevisionRequestResult` | `ArtifactIo` | content-addressed | G2 integrations |
| `BuildCiSummary` | `IWorkContextActivities` | `autodev.integrations` | `CiSummaryRequest` -> `CiSummaryResult` | `Redaction` | read-only; logs re-read by run ID; summary content-addressed | G2 integrations |
<!-- END GENERATED ACTIVITY TABLE -->

Options names refer to `ActivityOptionsCatalog`. Values are from spec Sections 10.6 and 11.3; `RepoFetch`,
`SandboxWork`, `ChangesetValidation`, `FinOps` and `OpsBatch` have no Section 10.6 row and are documented AutoDev
choices.

Activities added in phase 3 (all G2, on `autodev.integrations`):

- **`ReadArtifactFacts`** (`IArtifactFactsActivities`, moved from G1 unchanged): allowlisted routing facts
  (`FactKeys.All`) from a step artifact, plus a plan option's scope expanded at the pin. Values are enums, numbers, IDs
  and repo paths, never free text. `intake.safety_flags` yields `injection` and `riskDelta` (review finding HYG-3).
- **`RenderProvenance`** (`IArtifactActivities`): the PR body's `pr.provenance` block. Spec 6.5 calls it
  "a deterministic provenance block", so it is an activity rendered by code from `ProvenanceRequest` facts and the
  manifests of the changeset and `Producers`; no model authors it, and it is the only part of the PR body that may
  reference an issue (`JiraKey`). Decided in phase 3 (contract request C3): deterministic, not a pr-narrator output.
- **`BuildCiSummary`** (`IWorkContextActivities`): `ci.summary` for `ci-triage` from one CI run of the AutoDev PR, read
  with the read-only GitHub App; log excerpts pass redaction, so it uses the `Redaction` options.
- `RenderProvenance` and `BuildCiSummary` have default interface bodies that throw
  `NotImplementedException("TODO(spec ...)")`, so implementations written before phase 3 still compile and a worker
  never fakes them. G2 overrides both.

The sandbox controller's attempt API is HTTP, not an activity (`SandboxAttemptApi`, spec 5.4 Resume):
`POST /internal/sandboxes/reacquire` with `SandboxReacquireRequest` returns `SandboxReacquireResponse` (the lease bound to
the new attempt). Only the agent runner's mTLS identity may call it; the Hosts.Workers sandbox role serves it.
`Refusal()` gives `run_mismatch` or `stale_attempt`; `ToSandboxRequest()` is the acquire request the controller re-runs.
`AgentRunResult.Sandbox` returns the lease the run ended on, which `ExtractChangeset` and `ReleaseSandbox` must use.

## 5. Signed messages and identity (`AutoDev.Contracts.Security`)

- `VerifiedActorToken`: ES256 JWS, type `autodev-actor+jwt`, at most 5 minutes, claims `oid`, `roles`, `act`, `sub`,
  `nonce`, `rqh`, `src`, `iat`, `exp`, `auth_time`, `amr`, `acrs`, `jti`, `card_ch`, `card_id`, `dec` (the
  `DecisionKind` a `gate.decide` token authorizes) and `opt` (the plan option it approves). Any other action carrying
  `dec` or `opt`, or a blank `opt`, is `Malformed`, and `CreateAsync` refuses it. Verify with
  `Verify(token, keys, Workflow.UtcNow)`, `VerifyBound(..., action, subject, nonce)` or, for gate decisions,
  `TryVerifyDecision(..., gateId, nonce, decision, option, gateKind, ...)`, which also binds `opt` (section 10);
  `Read(token)` in handlers after the validator.
  Actions: `ActorActions`; subjects: the gate ID, the case workflow ID, or the pause command ID for `case.resume`.
- `GateCardAction` (`AutoDev.Contracts.Gates`): the gate card button JSON
  `{caseId, gateId, planVersion, planSha256, nonce, decision, option}`. The card renderer emits it with `ToJson()`;
  ingress and the signer parse it with `TryParse`.
- `SignalEnvelopes`: ES256 over `CanonicalEncoding` of the message kind, audience, key ID, times, nonce and the
  message's `CanonicalFields()`. Lifetime at most 72 h. `SignalEnvelopes.SignAsync(message, signer, now, lifetime,
  nonce)` then `message with { Envelope = ... }`.
- `TrustedKeys` and `KeyPurpose` (ActorToken, SignalEnvelope, LeaseSignal, KillSwitch): a key verifies only its purpose.
- `ITokenSigner`: the seam for Key Vault or Managed HSM signing (G4). `EcdsaTokenSigner` is local and tests only:
  `Generate(keyId, purpose)` for a process-local key, or `FromPkcs8(keyId, purpose, base64)` for the P-256 key the Local
  AppHost generates fresh for each run, so every Local process signs with, and trusts, the same key.
- `ResumeRules`: K2 and above need distinct APO and SEC assertions; an operator pause needs one OPS, APO or SEC.
- `SandboxRunTokens`: the per-run `sandboxd` token, derived from a shared key so it never enters Temporal history.

## 6. Errors, park reasons and payloads

- `ErrorTypes`: every non-retryable and retryable type the spec names (`SpendLimit`, `RateLimited`, `LlmUnavailable`,
  `BudgetPaused`, `BudgetExceeded`, `HeadMismatch`, `ChatAuth`, `DlpBlocked`, `GitHubAuth`, `HashMismatch`,
  `PolicyViolation`, `ImageNotAllowlisted`, `RedactionUnavailable`, ...).
- Error types added in phase 3 (groups delete their local constants). Throwers pass `nonRetryable` as listed; the
  activity options keep the spec 10.6 lists, and all of these park as `InfrastructureFault` when they end a phase.

  | Error type | Retryable | Thrown by |
  |---|---|---|
  | `LeaseExpired` | no | GitHub Writer: the repo lease expired before a push |
  | `StaleAttempt` | no | agent harness: a newer activity attempt owns the run |
  | `PatchConflict` | no | sandbox acquire: the stored workspace patch does not apply on the base SHA |
  | `UnsupportedPatch` | no | sandbox acquire: the patch artifact type carries no patch |
  | `RestoreFailed` | yes | sandbox acquire: `dotnet restore` against the mirror failed |
  | `EgressNotLocked` | yes | sandbox acquire: deny-all egress did not take effect (pod destroyed first) |
  | `MaterializeFailed` | yes | sandbox acquire: the workspace is not at the pinned SHA |
  | `AdminAuth` | no | FinOps: the Admin API rejected the key (401, 403) |
  | `CostReportBadRequest` | no | FinOps: the cost report request was rejected (400, 404) |

- `ParkReasons.FromErrorType(type)` -> `ParkReason`; `ParkReason.AutoResumes()` for LlmUnavailable and BudgetPaused.
- Artifact types added in phase 3 (`ArtifactTypes`; all `clean`, trust label `untrusted-derived`, case-artifact retention):

  | Type | Format | Data class | Producer -> consumer |
  |---|---|---|---|
  | `intake.duplicate_candidates` | JSON | `pii-tokenized` | `SearchDuplicateCandidates` -> `duplicate-judge` (fenced candidate text) |
  | `overlap.report` | JSON | `internal` | `FindOverlappingWork` -> PlanApproval card banner |
  | `agent.workspace_patch` | diff | `internal-code` | harness checkpoint -> `SandboxRequest.PatchRef` on the next attempt |
  | `agent.handoff` | JSON | `internal` | harness -> `AgentRunInput.HandoffNotesRef` of the next attempt |
  | `finops.cost_report` | JSON | `internal` | `FetchClaudeCostReport` -> `CostReport.ReportRef` (tenant-level) |
  | `intake.screened` | text | `pii-tokenized` | `content-safety-screen` post-processing -> triage, planner, revision (section 10) |

- Tenant-level scopes: `ArtifactScope.ForTenant(tenant, TenantAreas.FinOps, day)` holds artifacts that belong to no
  case, at `{env}/tenant/{area}/{yyyy}/{mm}/{dd}/{type}/{sha256}.{ext}` in `clean`. Only types with
  `ArtifactTypeInfo.TenantLevel` (today `finops.cost_report`) go there, and they go nowhere else.
- `PayloadGuard.EnsureWithinLimit(value)`: tests fail any payload over 256 KB.
- `AutoDevDataConverter.Create(keys)`: AES-256-GCM payload codec plus encoded failure attributes.

## 7. Stores (`AutoDev.Data`, `AddAutoDevData(config)`)

`AutoDev:Mode` Local registers in-memory stores; Production registers PostgreSQL (Entra token auth) and Azure Blob and
fails start-up without settings. `AutoDev:Data:Store` (`InMemory`, `Postgres`) and `AutoDev:Artifacts:Store`
(`InMemory`, `FileSystem`, `AzureBlob`) override the defaults.

| Interface | Used by | Table |
|---|---|---|
| `IInboxStore`, `IOutboxStore` | G4 ingress and dispatcher | `inbox_events`, `outbox_events` |
| `ICaseThreadStore` | G4 dispatcher | `case_threads`, `case_id_sequences` |
| `ICaseReadModel` | G4 portal and dispatcher | `case_read_model` |
| `IResumeAssertionStore` | G4 portal | `resume_assertions` |
| `IOutboundPostStore` | G2 chat, Jira and GitHub writers; `SweepOutboundPhi` | `outbound_posts` |
| `IIdempotencyStore` | G2, G3 | `idempotency_keys` |
| `ILedgerStore`, `ICaseTransitionRecorder`, `LedgerAnchorService` | G2 ledger and ops activities, G4 Governor | `ledger_events`, `ledger_anchors` |
| `IBudgetLedger` | G3 LLM steps and harness, G2 control and FinOps | `case_budgets`, `tenant_daily_spend`, `budget_holds`, `cost_entries`, `budget_adjustments` |
| `IKillSwitchStore` | G2 control, G4 portal and Governor | `kill_switches` |
| `ICheckpointStore` | G3 harness | `agent_checkpoints` |
| `IArtifactStore` (`ArtifactStore` over `IBlobBackend` and `IArtifactIndex`) | everyone writing artifacts | `artifact_index` |

`PostgresMigrator` applies `src/AutoDev.Data/Migrations/*.sql` under an advisory lock (`AutoDev:Data:MigrateOnStart`).

Migration `0002_integration` (phase 3):

- **Inbox:** `InboxRouting` and `InboxRoutingKinds` (the `inbox_events.routing` schema) live in `AutoDev.Data.Inbox`.
  The minted actor token is no longer part of it: `InboxRow.ActorToken` (`InboxActorToken(token, expiresAt)`) is stored
  in `actor_token`, cleared by `MarkDispatchedAsync` and by `PurgeExpiredActorTokensAsync(now)`. The migration strips
  any `actorToken` left in routing JSON.
- **Dispatch back-off:** `RecordFailureAsync(key, code, now, notBefore)` sets `not_before`; no relay replica claims the
  row before it.
- **Reopen:** `ICaseThreadStore.ReopenAsync(threadKey, inboxKey, now)` is idempotent by the inbox row
  (`case_threads.reopen_inbox_key`, unique), and serializes concurrent reopens of a thread.
- **PR index:** `ICaseReadModel.FindByPrAsync(tenant, repo, number)`; `pr_repo` and `pr_number` are generated from the
  stored `CaseStatus.Pr` (repo lower-cased), so they never drift from it.
- **Resume assertions:** `IResumeAssertionStore` holds one live `case.resume` assertion per person and pause command,
  shared by portal replicas.
- **Outbound posts:** `IOutboundPostStore` records `OutboundPost` metadata (target, location built from IDs, content
  hash, optional content ref) once per event key; the sweep pages with `ListAsync(..., afterSequence, limit)`.
- **Tenant-level artifacts:** no schema change; `artifact_index.case_id` holds `tenant`.

## 8. Observability (`AutoDev.Observability`)

- `AutoDevTelemetry.Source` and `.Meter` (name `AutoDev`) with every Section 7.4 instrument; `MetricLabels`,
  `TelemetryAttributes`, `SpanNames`.
- `LogEvents` ranges: Shared 1 to 999, Workflows 1000s, Integrations 2000s, GitHub 3000s, LlmSteps 4000s, Agents 5000s,
  Policy 6000s, Edge 7000s, Sandbox 8000s, FinOps 9000 to 9499, Hosts 9500 to 9999. `LogEventNames` holds the Section 7.3
  event names. Phase 3 added `Workflows.NotificationDebt` (1021) and `Workflows.CaseTransition` (1022);
  `LlmSteps.StepCompleted`, `OutputRejected` and `StepFromStore` (4010 to 4012) and the gateway's `GatewayAdmission`,
  `GatewayUpstream` and `GatewaySpendLimited` (4100 to 4102); `Policy.Routing`, `Risk` and `GateSnapshot` (6001 to 6003),
  with matching `LogEventNames`. Stage R1 added the review-fix events listed in section 10.
- `builder.AddAutoDevObservability(serviceName)`, `app.MapAutoDevHealth()` (`/healthz`, `/readyz`; tag readiness checks
  with `HealthTags.Ready`), `TemporalTelemetry.Runtime` and `TemporalTelemetry.CreateInterceptor()` for Temporal clients.

## 9. Phase 3 contract changes (stage S2)

Additive record members (all default to the old behaviour):

| Record | Member | Meaning |
|---|---|---|
| `PhaseParameters` | `InboxRefs`, `Channel`, `Synthetic` | intake inputs (C2) |
| `RoutingDecision` | `ForkOwner` | bot-org fork owner from the routing policy (C6) |
| `RiskPolicyRequest` | `ApprovedOptionRef` | the approved `plan.options` for the `contractChanges` check (C13) |
| `ReviewComments` | `ThreadPaths`, `RequestedPaths()` | each thread's repo paths, by thread index (C4) |
| `JiraIssueRequest`, `JiraCommentRequest` | `RequesterOid` | "on request of" (spec 8.6), rendered through the principal directory (C14) |
| `SandboxRequest` | `WritableScope` | globs a writable pod may write; empty means the mode's default (C9) |
| `ReproConfirmRequest` | `ReproTestNames` | the tests `submit_repro` named (C9) |
| `AgentRunResult` | `ReproTestNames` | Reproducer: those names as values, so the workflow can pass them on (C9) |
| `AgentRunResult` | `TranscriptSegments`, `Sandbox` | every transcript segment; the lease the run ended on (C12, C17) |
| `VerifiedActor` | `Decision` (`dec`) | the decision a `gate.decide` token authorizes (C11) |
| `ArtifactTypeInfo` | `TenantLevel` | the type lives in tenant-level scopes (C16) |

## 10. Review fixes (stage R1)

Shared changes for the 2026-11-28 review (`design/review/FIX-PLAN.md`). Every change is additive with a default, so
older payloads, tokens and callers keep working.

**Security (`AutoDev.Contracts.Security`).**

| Member | Meaning |
|---|---|
| `VerifiedActor.Option` (`opt` claim) | The plan option a `gate.decide` token approves (SEC-2). Optional; the signer mints it from `GateCardAction.Option` or the portal form |
| `VerifiedActorToken.TryVerifyDecision(token, keys, now, gateId, nonce, decision, option, gateKind, out actor, out rejection)` | The decision check plus the option binding: a carried `opt` must equal `option` exactly; an Approve on a PlanApproval gate must carry `opt`. Either failure is `TokenRejection.WrongOption` |
| `VerifiedActorToken.RequiresOption(gateKind, decision)` | True only for an Approve on a PlanApproval gate |
| `TokenRejection.WrongOption` | `opt` missing where required, or different from the submitted option |
| `VerifiedActor.HasStepUpWithin(window, now, requiredAuthContext)` | Step-up whose `acrs` contains exactly the required context (SEC-7); null means any context, and `""` never matches. The two-argument overload equals passing null |
| `VerifiedActor.EffectiveRoles(snapshotRoles)` | Snapshot roles confirmed by the token's live roles; contextual roles exempt (SEC-3) |
| `ActorRoleExtensions.IsContextual(role)` | True for Requester and CaseOwner, which are decided by object ID |

**Gates (`AutoDev.Contracts.Gates`).**

| Member | Meaning |
|---|---|
| `GateSpec.RequiredAuthContext` (`string?`) | The authentication context a step-up must satisfy (SEC-7) |
| `GateSpec.CodeownerOids` | CODEOWNERS of the scope, snapshotted at open; the only people `Reassign` may add (SEC-5) |
| `GateSpec.EngineeringManagerOids` | The owning team's EMs from routing (SEC-4, SEC-5) |
| `GateSpec.Reassigned(added, nonce)` | Behaviour change: added people get only `GateSpec.ReassignedRoles` (PlanApprover); the request's roles are ignored (SEC-5) |
| `GateDecision.EffectiveRoles` (`IReadOnlyList<ActorRole>?`) | The roles that counted for the decision; quorum and role slots use them when present (SEC-3) |
| `GateView.RequiresStepUp`, `RequiredAuthContext` | The portal reads step-up from the gate, not the case tier (SEC-7) |
| `GateView.OverlapAcknowledgementRequired`, `QuarantineAcknowledgementRequired`, `Budget` | What the portal decision form must collect (FUNC-1) |

**Cases, ingest and artifacts.**

| Member | Meaning |
|---|---|
| `CaseSnapshot.StartVerified` | The first message arrived as a verified `RegisterMessage` (SEC-1). `CurrentSchemaVersion` is 2; `Upcast()` lifts schema 1 to 2 with `StartVerified = true`, because schema 1 snapshots came only from continue-as-new of verified cases |
| `RedactionResult.InjectionSuspected` | The deterministic injection heuristics matched; it can only raise risk (HYG-3) |
| `ArtifactTypes.IntakeScreened` (`intake.screened`) | One `intake.redacted` input after the screen: quoted spans removed by exact match, or the whole text withheld when the whole message is quarantined. Stored like `intake.redacted` (`clean`, text, `untrusted-derived`, 1 year; data class `pii-tokenized`) (HYG-4) |

**Sandbox protocol (`src/protos/sandboxd.proto`).** `BindRequest.denied_read_globs = 6` (`repeated string`): the
PHI-fixture deny-list. sandboxd refuses reads of matching files on the resolved real path and skips them in
`search_code` (HYG-1). An old controller sends none, which means no deny-list.

**Log events (`LogEvents`, `LogEventNames`).**

| ID | Constant | Event name | Emitted for |
|---|---|---|---|
| 1023 | `Workflows.SnapshotStartRefused` | `case.snapshot_refused` | a fresh run carried a snapshot and it was ignored (SEC-1) |
| 1024 | `Workflows.StartUnverified` | `case.start_unverified` | no verified start message in time (SEC-1) |
| 1025 | `Workflows.OutcomeHeldWhilePaused` | `case.outcome_held` | a result landed while Paused and was held (WF-1) |
| 1026 | `Workflows.GateReopened` | `gate.reopened` | a gate reopened with a new nonce after Parked (WF-5) |
| 1027 | `Workflows.ScreenFailedClosed` | `intake.screen_failed_closed` | the content-safety screen refused, failed or flagged (HYG-3) |
| 2012 | `Integrations.InjectionSuspected` | `redaction.injection_suspected` | the injection heuristics matched (HYG-3) |
| 4013 | `LlmSteps.RenderRefused` | `llm.render_refused` | a `restricted` or `phi` artifact was refused as model input (HYG-3) |
| 6004 | `Policy.ComponentRejected` | `policy.component_rejected` | a component is not in the catalog (HYG-5) |
| 7003 | `Edge.PortalAccessDenied` | `portal.access_denied` | a security-sensitive case view was refused (SEC-6) |
| 7004 | `Edge.GuestSignInRejected` | `portal.guest_rejected` | a guest or external account was refused at sign-in (SEC-6) |
| 8002 | `Sandbox.PhiFixtureDenied` | `sandbox.phi_fixture_denied` | sandboxd refused or skipped a deny-listed file (HYG-1) |

`AutoDev.Data` needed no change: `IOutboundPostStore.RecordAsync` already accepts `OutboundTarget.Commit` (HYG-2).
