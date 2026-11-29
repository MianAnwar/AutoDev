# Local development

Local mode runs the whole system on one machine with **no secrets and no real data**. Every service starts with
`AutoDev:Mode=Local`, which registers the in-memory or fake implementation of each external system and generates fresh
signing keys for each run. Production code paths that need real settings fail fast instead of falling back to fakes.

## Prerequisites

- The .NET SDK in `global.json` (10.0.401; later feature bands roll forward).
- Docker (the AppHost runs the Temporal dev server, PostgreSQL and Redis as containers).
- Optional: the [Temporal CLI](https://docs.temporal.io/cli), to start a dev server yourself when you run one host
  outside the AppHost.

## Build and test

```bash
dotnet build AutoDev.sln
dotnet test --solution AutoDev.sln
dotnet test --project tests/AutoDev.Agents.Tests      # one project
```

- Tests use Microsoft.Testing.Platform with xunit.v3. Pass `--project` or `--solution`. Do not add build flags such as
  `-nologo`: they reach the test app, which then runs zero tests.
- **PostgreSQL tests** skip unless `AUTODEV_TEST_PG` is set. Use a throwaway container with a unique name, and stop
  only the container you started:

  ```bash
  docker run -d --rm --name autodev-pg-$USER -e POSTGRES_PASSWORD=dev -p 55432:5432 postgres:17
  export AUTODEV_TEST_PG="Host=localhost;Port=55432;Username=postgres;Password=dev;Database=postgres"
  dotnet test --project tests/AutoDev.Contracts.Tests
  docker stop autodev-pg-$USER
  ```

- **Golden files.** Card snapshots and replay histories are plain golden files (Verify is not used). Regenerate replay
  histories after an intended workflow change with
  `AUTODEV_REGENERATE_HISTORIES=1 dotnet test --project tests/AutoDev.Replay.Tests`, then review the diff.
- **Evals bench:** `dotnet run --project tests/AutoDev.Evals -- --out eval-out` grades the sample bench with the
  deterministic graders and exits 1 when a release gate fails. The LLM judge is off unless you pass `--llm-judge` and set
  `AUTODEV_EVALS_ALLOW_LLM_JUDGE=1`.

## Run everything with the AppHost

```bash
dotnet build AutoDev.sln          # the local sandbox launcher runs the built AutoDev.Sandbox.Daemon.dll
dotnet run --project aspire/AutoDev.AppHost
```

The Aspire dashboard opens at `http://localhost:15180` and lists every resource with its logs, traces and endpoints.

| Resource | What it is |
|---|---|
| `temporal` | The Temporal CLI dev server in a container, with its UI |
| `postgres`, `redis` | PostgreSQL 17 (database `autodev`, migrated on start) and Redis 7 |
| `llm-gateway` | The gateway; it forwards no credential unless you configure a key (below) |
| `approval-signer`, `ingress`, `dispatcher`, `portal`, `governor` | The edge services |
| `orchestrator`, `phases` | The two workflow hosts |
| `worker-integrations`, `worker-github-write`, `worker-llm`, `worker-agents-explore`, `worker-agents-implement`, `worker-sandbox`, `worker-verify`, `worker-finops` | One `AutoDev.Hosts.Workers` process per role, each with only its own settings |

What Local mode uses instead of the real systems:
- **Chat, Jira and GitHub:** fakes that record what would have been posted.
- **Claude:** a scripted client that returns canned responses, unless you set a key (below).
- **Artifacts:** a file-system store under the system temp folder (`autodev-apphost/run-<timestamp>`).
- **Sandboxes:** `sandboxd` as a local process (no VM and no network policy; development only).
- **Keys:** fresh P-256 signing keys, a payload codec key and a run-token key, generated in memory for each run and
  passed to the processes as environment variables (`AutoDev:LocalKeys:{Purpose}`). Nothing is written to disk.
- **Portal sign-in:** development ID tokens, with a banner on every page.

### Send a report

Ingress maps `POST /dev/messages` in Local mode only. It stores the message like a Slack mention from workspace
`TLOCAL` and returns the inbox key and thread key. Take the ingress `http` endpoint from the dashboard:

```bash
curl -s -X POST "$INGRESS/dev/messages" -H 'Content-Type: application/json' \
  -d '{"text": "<@UAUTODEV> new The shift export drops the last row when the week ends on a Sunday"}'
```

The thread key has the form `slack:TLOCAL/CLOCAL/<thread>`. To answer a clarification, post again with
`"thread": "<thread>"` and a text that mentions AutoDev. Follow the case in the Temporal UI (`case/{caseId}`) and in the
portal, where you can approve the plan as the development user.

### Use a real Claude key (synthetic data only)

```bash
dotnet user-secrets set Parameters:anthropic-api-key <key> --project aspire/AutoDev.AppHost
```

The key goes only to `llm-gateway`; the workers never see it. **Use a key from the non-HIPAA evaluation organization and
only synthetic data** (spec decision D9). Never use a production key or paste real reports, PHI or customer data into a
local run.

## Run one host by hand

Each host runs on its own with `appsettings.json` defaults (Local mode, Temporal at `localhost:7233`):

```bash
temporal server start-dev                                   # in another terminal
dotnet run --project src/AutoDev.Hosts.Orchestrator
dotnet run --project src/AutoDev.Hosts.Workers -- --AutoDev:Worker:Roles=llm
dotnet run --project src/AutoDev.Hosts.Workers -- check --AutoDev:Worker:Roles=integrations   # validate wiring and exit
```

Without the AppHost each process generates its own payload key, so processes started separately cannot read each
other's payloads. Use the AppHost for anything that crosses processes.

Settings come from `appsettings.json`, then user-secrets (Development environment), then environment variables
(`AutoDev__Section__Key`), then the command line. [configuration.md](configuration.md) lists every setting.

## Troubleshooting

| Symptom | Cause |
|---|---|
| `dotnet test` reports zero tests | A build flag such as `-nologo` was passed, or neither `--project` nor `--solution` was |
| PostgreSQL tests are skipped | `AUTODEV_TEST_PG` is not set |
| A host exits with `BUILD_ID is not set` | `AutoDev:Mode=Production` without `BUILD_ID`; Local mode does not need it |
| A worker exits with `Least privilege: roles ... must not hold ...` | It was given another role's setting (`RoleSettingsGuard`); give each role only its own settings |
| Start-up fails naming `ANTHROPIC_OPEN_TELEMETRY` | One of those variables is set; unset it (spec 7.7 forbids them) |
| A worker cannot reach `sandboxd` | Build the solution first, so `AutoDev.Sandbox.Daemon.dll` exists for the local launcher |
