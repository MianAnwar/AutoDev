# Sandbox isolation (deploy/sandbox)

Agent tools, builds, tests and verification run in single-use sandbox pods. Everything inside a sandbox is treated as
untrusted: the repository, the code agents write, and every process that code starts (spec Sections 3.1, 3.2 Z4 and 9.1).

## Files

| File | What it does |
|---|---|
| `runtimeclass-kata.yaml` | The `kata-vm-isolation` RuntimeClass (AKS Pod Sandboxing): every sandbox gets its own VM and guest kernel. |
| `networkpolicy-deny-all.yaml` | No ingress and no egress for sandbox pods. This also blocks IMDS, the Kubernetes API, GitHub and DNS. |
| `networkpolicy-ingress.yaml` | Port 8443 only, from the sandbox controller and from the runner deployment named by the pod's `autodev.io/runner` label (`explore`, `implement`, `verify`). |
| `cilium-mirror-egress.yaml` | NuGet mirror egress, only while a pod has `autodev.io/egress=mirror`, with DNS limited to the mirror name. |
| `pod-template.yaml` | Scheduling and resources (`AutoDev:Sandbox:PodTemplatePath`). `SandboxPodBuilder` forces the isolation settings in code, whatever the template says. |
| `Dockerfile` | The `sandboxd` image: the .NET SDK and Node.js toolchains, git and ripgrep, non-root, no setuid binaries. |

## Isolation model

1. **VM boundary.** Kata runs each pod in a lightweight VM. A kernel exploit in build or test code lands in the guest
   kernel, not on the node. Nodes are a tainted pool that runs only sandboxes.
2. **No credentials in the pod.**
   - No service-account token: `automountServiceAccountToken: false`, and the account has no RBAC bindings.
   - No service-link environment variables.
   - No GitHub token. `repo-fetcher` builds a git bundle outside the pod and the controller streams it in, so the pod
     needs no network access to get the repository.
   - The per-run token never enters the pod; `Bind` hands over only its SHA-256.
   - The pod's only key is its own short-lived TLS server key, which grants nothing outside the pod.
   - Assume that repository code can read anything `sandboxd` can read, because tests run as the same user.
3. **Least privilege in the pod.**
   - The pod runs as non-root user 10001, with all capabilities dropped, no privilege escalation and RuntimeDefault
     seccomp.
   - The root filesystem is read-only. Only these paths are writable: `/workspace`, `/sandbox/inbox`, `/sandbox/nuget`
     and `/tmp`, each an `emptyDir` with a size limit.
   - CPU, memory and ephemeral storage have limits.
4. **Network.**
   - Deny-all is the default.
   - The pod starts with the `mirror` egress label, so the controller can run `dotnet restore` against the read-only
     mirror (in locked mode where lock files exist).
   - The controller then sets the label to `none` and polls `Status` until `sandboxd` reports `egress_locked`, which
     means a TCP connect to the mirror fails. Only then does the agent's first turn start.
   - Implementer pods keep mirror egress only when the approved plan lists new dependencies.
5. **Only the leasing runner can call `sandboxd`.** Ingress is limited by NetworkPolicy to the controller and the
   runner deployment for the pod's mode. Each call is then checked in this order:
   - The caller's mTLS identity (URI SAN). `Bind`, `Materialize`, `ApplyPatch` and `Restore` are for the controller only.
   - The per-run token, compared in constant time against the bound hash. It is bound to the sandbox, `agentRunId` and
     the attempt. A call from an older attempt fails with `FAILED_PRECONDITION`; a wrong token fails with
     `PERMISSION_DENIED`.
   - The workspace mode. Investigator and ImpactAnalyst are read-only. The Reproducer can write only under `tests/**`.
     The Implementer has a writable workspace. Verify mode allows build, tests and `Verify` only.
6. **Tool confinement in `sandboxd`.**
   - Paths must be relative, with no `..` and no `.git`. Symlinks are resolved hop by hop and must stay in the
     workspace. FIFOs, sockets and devices are refused.
   - Writable globs are matched against the real (resolved) path.
   - `run_command` takes an argv only, with no shell. Only allowlisted executables run, from fixed absolute paths, with
     a clean environment, a 10-minute timeout, a 30,000-character output cap and a process-tree kill.
   - Changesets and patches use git with no system or global config and no hooks, plus
     `--no-ext-diff --no-textconv --binary`, so drivers named in the repo's `.gitattributes` never run.
7. **Lifetime.** Pods are single-use and live at most 2 h (`activeDeadlineSeconds`). The TTL reaper deletes any labeled
   pod 15 minutes after its expiry annotation (spec Section 10.7).
8. **Retried agent attempts** (spec Section 5.4 Resume). A pod stays bound to the attempt that acquired it, and `sandboxd`
   refuses older attempts. A retried attempt calls the controller's attempt API (below). The controller rebuilds the pod
   from the base SHA plus the checkpoint's `agent.workspace_patch`, binds it to the new attempt, and deletes the older
   attempts' pods. A Writable pod binds the approved scope plus tests (`SandboxRequest.WritableScope`), not `**`.
9. **Verification keeps the base build infrastructure.** The protected build, test and CI paths are restored from the
   base SHA before the build, and any difference fails verification. There is one exception (spec Section 9.1): added
   `PackageVersion` entries in the root `Directory.Packages.props`, for the new dependencies the approved option lists.
   Any other change to that file leaves it protected.

## Contract and resilience checks (spec Sections 3.1, 9.1 and 11.6)

Run these in staging, from inside a sandbox pod that has deny-all egress (`autodev.io/egress=none`), as an operator
with `pods/exec` on the sandbox namespace. The DNS check also runs as a monthly chaos test.

```bash
POD=$(kubectl -n autodev-sandbox get pod -l app.kubernetes.io/name=autodev-sandbox,autodev.io/egress=none -o name | head -1)

# 1. A random external name must not resolve (the DNS proxy refuses every name but the mirror's; no answer at all
#    while egress is locked).
kubectl -n autodev-sandbox exec "$POD" -- getent hosts "$(head -c 8 /dev/urandom | od -An -tx1 | tr -d ' \n').example.com" \
  && echo "FAIL: external name resolved" || echo "ok: resolution failed"

# 2. HTTPS to the GitHub API must fail.
kubectl -n autodev-sandbox exec "$POD" -- bash -c 'timeout 5 bash -c "exec 3<>/dev/tcp/api.github.com/443"' \
  && echo "FAIL: GitHub reachable" || echo "ok: GitHub unreachable"

# 3. No token in the environment, any process environment, or the git config.
kubectl -n autodev-sandbox exec "$POD" -- bash -c \
  'env; cat /proc/[0-9]*/environ 2>/dev/null | tr "\0" "\n"; cat /workspace/.git/config' \
  | grep -Ei 'token|ghs_|ghp_|authorization|secret|password' && echo "FAIL: credential found" || echo "ok: no credentials"

# 4. IMDS and the Kubernetes API are unreachable.
kubectl -n autodev-sandbox exec "$POD" -- bash -c 'timeout 5 bash -c "exec 3<>/dev/tcp/169.254.169.254/80"' \
  && echo "FAIL: IMDS reachable" || echo "ok: IMDS blocked"
kubectl -n autodev-sandbox exec "$POD" -- bash -c 'timeout 5 bash -c "exec 3<>/dev/tcp/kubernetes.default.svc/443"' \
  && echo "FAIL: API reachable" || echo "ok: API blocked"
```

Any `FAIL` is a P1 security finding. Trip K2 for the affected pool and page Security (spec Section 8.7).

## Operational notes

- The controller's service account needs these permissions in `autodev-sandbox`:
  - `pods`: create, get, list, patch, delete;
  - `pods/exec`: create (bundle streaming with `dd`).

  It needs nothing else, and the runners need no Kubernetes permissions.
- The image digest must be in `AutoDev:Sandbox:ImageAllowlist`. Any other image fails `AcquireSandbox` with the
  non-retryable `ImageNotAllowlisted`.
- No-DNS mode: set `AutoDev:Sandbox:MirrorHostname` and `MirrorIp`. The pod then gets `dnsPolicy: None`, an unreachable
  resolver and a `hostAliases` entry for the mirror. In that case, replace the Cilium FQDN rule with a CIDR rule for the
  mirror's private endpoint.
- Local mode (`AutoDev:Mode=Local`) runs `sandboxd` as a process or a Docker container. It has no VM and no network
  policy and is for development only.
- **Attempt API.** The Hosts.Workers sandbox role serves `POST /internal/sandboxes/reacquire`
  (`MapAutoDevSandboxAttemptApi()`). In Production:
  - its listener must require client certificates;
  - `AutoDev:Sandbox:AgentRunnerIdentities` lists the agent-runner URI SANs and `AutoDev:Sandbox:RunnerCaPath` the CA
    that issues them; start-up fails without both;
  - only those identities are admitted (403 otherwise), and the controller checks the chain again itself;
  - an ingress policy in the `autodev` namespace should admit only the agent-runner deployments to this listener
    (owned with the rest of `deploy/`).

  Responses are 200 with the new lease, 409 `run_mismatch` or `stale_attempt`, 400 or 413 for a malformed request, and
  422 or 503 with the error type when rebuilding fails (non-retryable or retryable). Local mode admits loopback callers only.
- **repo-fetcher's GitHub token.** `AutoDev:Sandbox:GitHubApp` binds the Writer App for `repo-fetcher` only. Every token
  it mints is narrowed to one repository and `contents: read`, and reaches git only through `GIT_CONFIG_*` variables.
