using AutoDev.AppHost;
using TemporalCommunity.Aspire.Hosting;

// Local AutoDev (spec Section 11.1): the Temporal dev server, PostgreSQL and Redis in containers, every service and every
// worker role as its own process in Local mode, with fresh keys for each run (LocalRunSecrets). The scripted model answers
// LLM calls unless the AppHost's user-secrets hold a Claude key:
//   dotnet user-secrets set Parameters:anthropic-api-key <key> --project aspire/AutoDev.AppHost
// Local mode uses fakes for Slack, Teams, Jira and GitHub; never point it at real data.
#if DEBUG
const string BuildConfiguration = "Debug";
#else
const string BuildConfiguration = "Release";
#endif
const string PortalClientId = "autodev-portal-local";   // the audience of the portal's development ID tokens; not a secret

var builder = DistributedApplication.CreateBuilder(args);

var run = LocalRunSecrets.Generate(DateTimeOffset.UtcNow);
string configRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", "..", "config"));
string runRoot = Path.Combine(Path.GetTempPath(), "autodev-apphost", $"run-{run.StartedAt:yyyyMMdd-HHmmss}");
string artifactsRoot = Path.Combine(runRoot, "artifacts");
string sandboxdAssembly = Path.Combine(Path.GetDirectoryName(new Projects.AutoDev_Sandbox_Daemon().ProjectPath)!, "bin", BuildConfiguration, "net10.0", "AutoDev.Sandbox.Daemon.dll");
bool realClaude = !string.IsNullOrEmpty(builder.Configuration["Parameters:anthropic-api-key"]);

// Infrastructure. Images are pinned: the Temporal CLI dev server, and the PostgreSQL and Redis majors the tests use.
var temporal = builder.AddTemporalDevContainer("temporal", options => options.ImageTag = "1.10.1");
var database = builder.AddPostgres("postgres").WithImageTag("17").AddDatabase("autodev");
var redis = builder.AddRedis("redis").WithImageTag("7-alpine");

// autodev-llm-gateway: the only holder of the Claude key. Local mode keeps its token buckets in memory (G3), so Redis is
// provisioned for parity with Production and passed along unused.
var gateway = builder.AddProject<Projects.AutoDev_LlmGateway>("llm-gateway").WithLocalMode()
    .WithEnvironment("AutoDev__LlmGateway__RedisConnectionString", redis).WaitFor(redis);
if (realClaude) gateway.WithEnvironment("AutoDev__LlmGateway__LocalApiKey", builder.AddParameter("anthropic-api-key", secret: true));

// Edge services (spec Section 3.1).
var signer = builder.AddProject<Projects.AutoDev_ApprovalSigner>("approval-signer").WithLocalMode()
    .WithData(database, artifactsRoot)
    .WithEnvironment("AutoDev__ApprovalSigner__Tenant", AutoDevResourceExtensions.Tenant)
    .WithEnvironment("AutoDev__Portal__Oidc__ClientId", PortalClientId)
    .WithEnvironment("AutoDev__Portal__Oidc__LocalDevSigningKey", run.PortalDevTokenKey)
    .WithSigningKey(run.ActorToken);
builder.AddProject<Projects.AutoDev_Ingress>("ingress").WithLocalMode()
    .WithData(database, artifactsRoot)
    .WithEnvironment("AutoDev__Ingress__Tenant", AutoDevResourceExtensions.Tenant)
    .WithEnvironment("AutoDev__ApprovalSigner__Client__BaseUrl", signer.GetEndpoint("http"));
builder.AddProject<Projects.AutoDev_Dispatcher>("dispatcher").WithLocalMode(http: false)
    .WithData(database, artifactsRoot).WithTemporal(temporal, run)
    .WithEnvironment("AutoDev__Dispatcher__Tenant", AutoDevResourceExtensions.Tenant)
    .WithSigningKey(run.SignalEnvelope);
builder.AddProject<Projects.AutoDev_Portal>("portal").WithLocalMode()
    .WithData(database, artifactsRoot).WithTemporal(temporal, run)
    .WithEnvironment("AutoDev__Portal__Tenant", AutoDevResourceExtensions.Tenant)
    .WithEnvironment("AutoDev__Portal__Oidc__ClientId", PortalClientId)
    .WithEnvironment("AutoDev__Portal__Oidc__LocalDevSigningKey", run.PortalDevTokenKey)
    .WithEnvironment("AutoDev__ApprovalSigner__Client__BaseUrl", signer.GetEndpoint("http"))
    .WithSigningKey(run.KillSwitch)
    .WithPublicKey(run.ActorToken);
builder.AddProject<Projects.AutoDev_Governor>("governor").WithLocalMode();

// Workflow hosts (spec Sections 4.8 and 11.5).
builder.AddProject<Projects.AutoDev_Hosts_Orchestrator>("orchestrator").WithLocalMode().WithTemporal(temporal, run);
builder.AddProject<Projects.AutoDev_Hosts_Phases>("phases").WithLocalMode().WithTemporal(temporal, run);

// Activity workers: one process per role, each with only its own settings (AutoDev.Hosts.Workers RoleSettingsGuard).
IResourceBuilder<ProjectResource> Worker(string role) =>
    builder.AddProject<Projects.AutoDev_Hosts_Workers>($"worker-{role}").WithLocalMode().WithTemporal(temporal, run)
        .WithEnvironment("AutoDev__Worker__Roles", role);

Worker("integrations").WithData(database, artifactsRoot).WithPolicy(configRoot).WithTrustedKeys(run);
Worker("github-write").WithData(database, artifactsRoot)
    .WithEnvironment("AutoDev__GitHubWriter__BotOrg", "ssi-autodev")
    .WithEnvironment("AutoDev__GitHubWriter__Tenant", AutoDevResourceExtensions.Tenant);
Worker("finops").WithData(database, artifactsRoot);
Worker("llm").WithData(database, artifactsRoot).WithPolicy(configRoot).WithLlm(configRoot, gateway, realClaude);
var sandbox = Worker("sandbox").WithData(database, artifactsRoot).WithPolicy(configRoot).WithLocalSandboxes(run, sandboxdAssembly, runRoot);
// One TTL reaper per run: the sandbox controller's.
Worker("verify").WithData(database, artifactsRoot).WithPolicy(configRoot).WithLocalSandboxes(run, sandboxdAssembly, runRoot)
    .WithEnvironment("AutoDev__Sandbox__ReaperEnabled", "false");
foreach (string role in new[] { "agents-explore", "agents-implement" })
{
    // Agents drive the run's sandboxd over gRPC and re-acquire through the sandbox worker's attempt API (loopback in Local mode).
    Worker(role).WithData(database, artifactsRoot).WithPolicy(configRoot).WithLlm(configRoot, gateway, realClaude)
        .WithEnvironment("AutoDev__Agents__Sandbox", "Grpc")
        .WithEnvironment("AutoDev__Agents__SandboxControllerEndpoint", sandbox.GetEndpoint("http"))
        .WithEnvironment("AutoDev__Agents__RunTokenKeyBase64", run.RunTokenKey)
        .WaitFor(sandbox);
}

// Worker Deployment names: G1's two workflow hosts and AutoDev.Hosts.Workers' WorkerRoles.
WorkerVersions.PromoteWhenReady(builder, temporal,
[
    "autodev-orchestrator", "autodev-phases", "autodev-integrations", "autodev-github-writer", "autodev-llm-steps",
    "agent-runner-explore", "agent-runner-implement", "sandbox-controller", "verify-runner", "autodev-finops",
]);

builder.Build().Run();

