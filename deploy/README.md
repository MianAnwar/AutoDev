# Deploying AutoDev to AKS

Kustomize manifests for every AutoDev deployment in spec Section 3.1, except the sandbox pods, which the sandbox
controller creates from [`sandbox/`](sandbox/README.md). Nothing in this tree is a secret: secrets stay in Key Vault and
reach pods through workload identity or the Key Vault CSI driver.

```
deploy/
  base/                      one file per deployment, plus platform.yaml and otel-collector.yaml
    config/                  non-secret settings per deployment (KEY=VALUE, read with envFrom)
  components/environment/    replacements that copy an environment's IDs into the base
  overlays/dev, overlays/prod
    environment.yaml         tenant, Key Vault, build ID, Temporal namespace, one client ID per workload identity
    config/*.env             the environment's settings, merged into the base maps
    public-endpoints.yaml    Ingress objects for the hooks, portal, Governor and codec hosts
  sandbox/                   Kata RuntimeClass, sandbox network policies, pod template (owned with the sandbox code)
  tools/check-manifests.py   static and rendered policy checks (run in CI)
```

## What each file deploys

Every deployment file holds its ServiceAccount (workload identity), SecretProviderClass, Deployment, Service,
NetworkPolicy, CiliumNetworkPolicy for external egress, and its autoscaler and PodDisruptionBudget where spec 10.1 calls
for one.

| File | Deployment | Image | Scaling (spec 10.1) |
|---|---|---|---|
| `ingress.yaml` | `autodev-ingress` | `autodev/ingress` | HPA 3 to 12, PDB 2, spread across zones |
| `dispatcher.yaml` | `autodev-dispatcher` | `autodev/dispatcher` | HPA 2 to 6 |
| `approval-signer.yaml` | `autodev-approval-signer` | `autodev/approval-signer` | 2 |
| `portal.yaml` | `autodev-portal` | `autodev/portal` | 2 |
| `governor.yaml` | `autodev-governor` | `autodev/governor` | HPA 3 to 6, PDB 2, spread across zones |
| `llm-gateway.yaml` | `autodev-llm-gateway` | `autodev/llm-gateway` | HPA 3 to 10 |
| `replay-runner.yaml` | `autodev-replay-runner` | `autodev/replay-runner` | 1 |
| `orchestrator.yaml` | `autodev-orchestrator` | `autodev/orchestrator` | KEDA `temporal`, workflow queue, 2 to 6 |
| `phases.yaml` | `autodev-phases` | `autodev/phases` | KEDA `temporal`, workflow queue, 2 to 8 |
| `integrations.yaml` | `autodev-integrations` | `autodev/workers` (role `integrations`) | KEDA activity backlog 20, 2 to 6 |
| `github-writer.yaml` | `autodev-github-writer` | `autodev/workers` (role `github-write`) | KEDA, 1 to 3 |
| `llm-steps.yaml` | `autodev-llm-steps` | `autodev/workers` (role `llm`) | KEDA activity backlog 20, 2 to 10 |
| `agent-runner-explore.yaml` | `agent-runner-explore` | `autodev/workers` (role `agents-explore`) | KEDA activity backlog 2, 2 to 12 |
| `agent-runner-implement.yaml` | `agent-runner-implement` | `autodev/workers` (role `agents-implement`) | KEDA activity backlog 2, 2 to 12 |
| `sandbox-controller.yaml` | `sandbox-controller` | `autodev/workers` (role `sandbox`) | KEDA, 2 to 4 (repo-fetcher's numbers; it runs in this process) |
| `verify-runner.yaml` | `verify-runner` | `autodev/workers` (role `verify`) | KEDA, 2 to 8 |
| `finops.yaml` | `autodev-finops` | `autodev/workers` (role `finops`) | 1 |
| `github-proxy.yaml` | `autodev-github-proxy` | `autodev/github-proxy` (not built yet) | 2 |
| `codec-server.yaml` | `autodev-codec-server` | `autodev/codec-server` (not built yet) | 1 |
| `otel-collector.yaml` | `autodev-otel-collector` | `otel/opentelemetry-collector-contrib`, pinned by digest | 1 (tail sampling) |

The HPAs scale on CPU today; the spec's request-rate, inbox-lag and check-run-backlog signals need a custom-metrics
adapter (TODO §10.1 in each file). Pods that need the `autodev-config` and `autodev-policy` release get it from the
`autodev/config-bundle` init container, which no project builds yet (TODO §8.10).

## Cluster prerequisites

- AKS with the **workload identity** and **Key Vault Secrets Store CSI driver** add-ons, **KEDA** 2.21 or later,
  **Azure CNI powered by Cilium** with Advanced Container Networking Services (FQDN policies), **cert-manager** with
  its **csi-driver** and **trust-manager**, and the **application routing** add-on (`app-routing-system`) behind
  Front Door with WAF.
- A tainted Azure Linux node pool with Pod Sandboxing for the sandboxes (`autodev.io/pool=sandbox`,
  taint `autodev.io/sandbox`).
- One user-assigned managed identity per workload in `overlays/<env>/environment.yaml`, each federated with
  `system:serviceaccount:autodev:<name>` and granted only its own Key Vault secrets and keys, its own PostgreSQL role
  (the role name is the deployment name) and the storage it needs.
- **Key Vault contents** (names as the SecretProviderClasses and settings expect): `temporal-api-key`,
  `temporal-payload-key-k1`, `temporal-replay-api-key`, `slack-signing-secret`, `slack-bot-token`,
  `github-webhook-secret`, `governor-webhook-secret`, `approval-signer-actor-hash-key`, `portal-actor-hash-key`,
  `portal-oidc-client-secret`, `sandbox-run-token-key`, `llm-gateway-redis-connection`,
  `appinsights-connection-string`, `jira-api-token`; the signing keys named in `config/*.env`; the per-workspace
  `claude-api-key-{workspace}` in the gateway's own vault; the Admin key in the separate FinOps vault.
- The CA key pair Secret `autodev-sandbox-ca-keypair` in both `autodev` and `autodev-sandbox` (the workload CA behind
  the `autodev-sandbox-ca` issuers in `base/platform.yaml`), provisioned by the platform team, never committed.
- A copy of the workload CA certificate only (Secret `autodev-workload-ca`, key `ca.crt`) in trust-manager's trust
  namespace: the `autodev-trust-bundle` Bundle adds it to the agent runners' trust store (`SSL_CERT_FILE`), because
  their mTLS client has no server CA setting yet.
- The `autodev-sandbox-nuget-config` ConfigMap in `autodev-sandbox` (a `NuGet.config` that points only at the
  read-only mirror).
- A namespace labelled `autodev.io/ci-runners: "true"` for the in-VNet CI runners that call the replay runner.

## Deploy

```bash
# 1. Sandbox isolation (owned with the sandbox code), and the controller's copy of the pod template.
kubectl apply -f deploy/sandbox/runtimeclass-kata.yaml -f deploy/sandbox/networkpolicy-deny-all.yaml \
  -f deploy/sandbox/networkpolicy-ingress.yaml -f deploy/sandbox/cilium-mirror-egress.yaml
kubectl -n autodev create configmap autodev-sandbox-pod-template \
  --from-file=pod-template.yaml=deploy/sandbox/pod-template.yaml --dry-run=client -o yaml | kubectl apply -f -

# 2. Everything else.
kubectl kustomize deploy/overlays/prod | python3 deploy/tools/check-manifests.py --rendered -
kubectl apply -k deploy/overlays/prod
```

Apply `base/platform.yaml`'s namespaces first on a new cluster (`kubectl apply -k` creates them in the same run, but
the sandbox objects in step 1 need `autodev-sandbox` to exist). The pod template cannot be generated by kustomize
because its default load restrictor refuses files outside the kustomization's folder.

**Release:** CI builds every image with the same build ID. Set it as `newTag` on every entry in the overlay's `images`
list and as `buildId` in `environment.yaml`; the environment component copies it into each pod's `BUILD_ID` (the Worker
Deployment build ID) and each KEDA trigger's `workerDeploymentBuildId`. Keep the previous version's workflow
deployments until their Pinned workflows drain (spec 4.8), or use the Temporal Worker Controller.

## Settings and secrets

- `config/common.env` goes to every pod: `AutoDev__Mode=Production`, the Temporal endpoint and namespace, the
  PostgreSQL host, the artifact accounts and the OTLP endpoint.
- Each deployment has its own map (`<deployment>-config`). A worker role never receives another role's settings:
  `AutoDev.Hosts.Workers` refuses to start if it does.
- Settings that are secrets but plain configuration values (the Temporal API key and payload keys, webhook and signing
  secrets, actor-hash keys, the portal's OIDC client secret, the run-token key, the gateway's Redis connection string)
  are listed in each deployment's SecretProviderClass, synced to the `<deployment>-kv` Secret while a pod mounts the
  volume, and read with `envFrom`. Every other secret is read from Key Vault by URI at run time.
- `AutoDev:Temporal` is bound by two classes: the workers read `Host` and `PayloadKeyId`, the edge services read
  `Address`, `UseTls` and `CurrentPayloadKeyId`. The overlays set both.
- [`../docs/configuration.md`](../docs/configuration.md) lists every setting.

## Network policy

- `autodev` is default-deny for ingress and egress (`base/platform.yaml`). DNS goes through Cilium's DNS proxy, and
  shared egress is granted by pod label: `azure.workload.identity/use` (Entra ID), `autodev.io/temporal` (Temporal
  Cloud), `autodev.io/data` (PostgreSQL, Blob) and `autodev.io/keyvault`. Every pod may send OTLP to the collector.
- Each deployment adds its own in-cluster rules and external FQDNs. Notably, `autodev-github-writer` may reach only
  `autodev-github-proxy`; agent runners reach only the LLM gateway, the sandbox pods and the controller's attempt API;
  the controller's attempt API (8443) admits only the two agent-runner deployments; workflow workers reach only
  Temporal.
- Public endpoints are admitted only from the application routing controller's namespace.

## Checks

```bash
python3 deploy/tools/check-manifests.py                                        # static checks, no kustomize needed
kubectl kustomize deploy/overlays/dev | python3 deploy/tools/check-manifests.py --rendered -
```

They fail on an `ANTHROPIC_OPEN_TELEMETRY*` or Claude key variable (spec 7.7), a Secret with data, a value that looks
like a credential, a container without the hardened security context, an unwired ConfigMap, Secret, identity or image,
or a value still `set-by-overlay`. CI also validates the rendered output against the Kubernetes and CRD schemas.
