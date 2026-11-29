using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using AutoDev.Activities.GitHubWriter.Api;
using AutoDev.Activities.Integrations.Chat;
using AutoDev.Activities.Integrations.GitHub;
using AutoDev.ApprovalSigner;
using AutoDev.Contracts;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Temporal;
using AutoDev.Data;
using AutoDev.Data.Cases;
using AutoDev.Data.Inbox;
using AutoDev.Dispatcher;
using AutoDev.Hosts.Workers;
using AutoDev.Ingress;
using AutoDev.Ingress.Dev;
using AutoDev.Sandbox.Controller.Provisioning;
using AutoDev.Workflows;
using AutoDev.Workflows.Cases;
using AutoDev.Workflows.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Temporalio.Api.OperatorService.V1;
using Temporalio.Client;
using Temporalio.Testing;

namespace AutoDev.Integration.Tests.Support;

/// <summary>
/// A whole Local AutoDev in one test process, wired by the hosts' own composition code against Temporal's time-skipping
/// test server (spec Sections 3.1, 11.1 and 11.6):
/// <list type="bullet">
/// <item><c>autodev-orchestrator</c> and <c>autodev-phases</c>: <c>AddAutoDevWorkflowWorker</c>, as their Program.cs files call it;</item>
/// <item>every activity role in one <c>WorkerHost.Build</c> (Local mode allows several roles per process), with the fake chat,
/// Jira and GitHub clients, the policy and config bundles from <c>config/</c>, the scripted Claude client, and the Local
/// sandbox provisioner over an in-process <c>sandboxd</c> (<see cref="InProcessSandboxd"/>);</item>
/// <item><c>autodev-approval-signer</c> and <c>autodev-ingress</c> (<c>ApprovalSignerApp</c>, <c>IngressApp</c>) on loopback HTTP,
/// and <c>autodev-dispatcher</c> (<c>AddAutoDevDispatcher</c>, as <c>DispatcherApp.Build</c> composes it).</item>
/// </list>
/// The processes share what Local runs share through PostgreSQL and the artifact folder: the inbox (one in-memory store
/// instance for ingress and dispatcher, standing in for the shared database) and a file-system artifact store. Keys are
/// generated per run (<see cref="RunKeys"/>).
/// </summary>
internal sealed class LocalStack : IAsyncDisposable
{
    public const string Tenant = "ssi-core";
    public const string CasesChannel = "CLOCAL";
    public const string SlackAppId = "A0LOCAL";
    public const string SlackSigningSecret = "e2e-signing-secret-not-real";
    public const string RequesterSlackId = "UREQUESTER";
    public const string ApproverSlackId = "UAPPROVER";
    public const string PortalClientId = "autodev-portal-e2e";

    /// <summary>A synthetic requester (not an approver).</summary>
    public const string RequesterOid = "00000000-0000-0000-0000-000000000901";

    /// <summary>In <c>@tk-owners</c> and <c>grp-autodev-approvers-timekeeping</c> of <c>config/local/directory.yaml</c>.</summary>
    public const string ApproverOid = "00000000-0000-0000-0000-0000000000a1";

    /// <summary>The case owner of <c>ssi/timekeeping-api</c> in <c>config/autodev-policy/routing.yaml</c>.</summary>
    public const string CaseOwnerOid = "00000000-0000-0000-0000-0000000000c0";

    private static readonly TimeSpan PollFor = TimeSpan.FromSeconds(90);
    private readonly List<IHost> _hosts = [];
    private readonly DirectoryInfo _root;

    private LocalStack(DirectoryInfo root, RunKeys keys, TimekeepingRepo repo, WorkflowEnvironment env)
    {
        _root = root;
        Keys = keys;
        Repo = repo;
        Env = env;
    }

    public RunKeys Keys { get; }

    public TimekeepingRepo Repo { get; }

    public WorkflowEnvironment Env { get; }

    public ITemporalClient Client => Env.Client;

    /// <summary>The activity workers (all roles in one Local process).</summary>
    public IHost Workers { get; private set; } = null!;

    public IHost Signer { get; private set; } = null!;

    public IHost Ingress { get; private set; } = null!;

    public IHost Dispatcher { get; private set; } = null!;

    public HttpClient IngressHttp { get; private set; } = null!;

    public string ArtifactsRoot => Path.Join(_root.FullName, "artifacts");

    /// <summary>Starts the test server and every host, and mirrors the repo's base commit into the fake GitHub.</summary>
    public static async Task<LocalStack> StartAsync()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("autodev-e2e-");
        RunKeys keys = RunKeys.Generate();
        TimekeepingRepo repo = TimekeepingRepo.Create(Path.Join(root.FullName, "origin"));
        ScriptedModel.Write(Path.Join(root.FullName, "model"), repo);
        string dotnet = FakeToolchain.Write(Directory.CreateDirectory(Path.Join(root.FullName, "tools")).FullName);

        WorkflowEnvironment env = await WorkflowEnvironment.StartTimeSkippingAsync(new() { DataConverter = AutoDevDataConverter.Create(keys.PayloadRing) });
        var attributes = new AddSearchAttributesRequest { Namespace = env.Client.Options.Namespace };
        foreach (Temporalio.Common.SearchAttributeKey key in AutoDevSearchAttributes.All) attributes.SearchAttributes[key.Name] = key.ValueType;
        await env.Client.Connection.OperatorService.AddSearchAttributesAsync(attributes);

        var stack = new LocalStack(root, keys, repo, env);
        try
        {
            await stack.StartHostsAsync(dotnet);
        }
        catch
        {
            await stack.DisposeAsync();
            throw;
        }
        return stack;
    }

    private async Task StartHostsAsync(string dotnet)
    {
        // autodev-orchestrator and autodev-phases (src/AutoDev.Hosts.Orchestrator and .Phases Program.cs).
        await StartAsync(WorkflowHost(TaskQueues.Orchestration, "autodev-orchestrator", WorkflowSets.Orchestration));
        await StartAsync(WorkflowHost(TaskQueues.Phases, "autodev-phases", [.. WorkflowSets.Phases, .. WorkflowSets.Operations]));

        // Chosen before start: the agent runners' AutoDev:Agents:SandboxControllerEndpoint is the sandbox role's own listener
        // (the Local attempt API for a retried agent attempt), and options are bound once.
        int workersPort = FreePort();
        Workers = await StartAsync(WorkerHost.Build(Args(WorkerSettings(workersPort)),
            builder => builder.Services.Replace(ServiceDescriptor.Singleton<ISandboxdLauncher>(new InProcessSandboxd(dotnet)))));
        // GitHub as the fakes see it: the Writer's target repo and the read-only reader's tree and head, at the repo's base commit.
        Workers.Services.GetRequiredService<FakeGitHub>().Seed(TimekeepingRepo.Repo, "main", TimekeepingRepo.Files, Repo.Sha);
        FakeGitHubReader reader = Workers.Services.GetRequiredService<FakeGitHubReader>();
        reader.Trees[Repo.Sha] = [.. TimekeepingRepo.Files.Keys];
        reader.Heads[$"{TimekeepingRepo.Repo.FullName()}:main"] = Repo.Sha;

        Signer = await StartAsync(ApprovalSignerApp.Build(Args(SignerSettings())));
        var inbox = new InMemoryInboxStore();
        Ingress = await StartAsync(IngressApp.Build(Args(IngressSettings(Address(Signer))),
            builder => builder.Services.Replace(ServiceDescriptor.Singleton<IInboxStore>(inbox))));
        IngressHttp = new HttpClient { BaseAddress = new Uri(Address(Ingress)) };

        // autodev-dispatcher, composed as DispatcherApp.Build does it, sharing the ingress inbox.
        HostApplicationBuilder dispatcher = Host.CreateApplicationBuilder(Args(DispatcherSettings()));
        dispatcher.Services.AddSingleton<IInboxStore>(inbox);
        dispatcher.Services.AddAutoDevData(dispatcher.Configuration);
        dispatcher.Services.AddAutoDevDispatcher(dispatcher.Configuration);
        Dispatcher = await StartAsync(dispatcher.Build());
    }

    private IHost WorkflowHost(string queue, string deployment, IEnumerable<Type> workflows)
    {
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(Args(Common()));
        builder.AddAutoDevWorkflowWorker(queue, deployment, workflows);
        return builder.Build();
    }

    // ---- Configuration, as the AppHost passes it to each process (only what the process uses) ----

    private Dictionary<string, string?> Common() => new(StringComparer.Ordinal)
    {
        ["AutoDev:Mode"] = "Local",
        ["AutoDev:Tenant"] = Tenant,
        ["AutoDev:Environment"] = "local",
        ["BUILD_ID"] = "local",
        ["AutoDev:Temporal:Host"] = Env.Client.Connection.Options.TargetHost,
        ["AutoDev:Temporal:Address"] = Env.Client.Connection.Options.TargetHost,
        ["AutoDev:Temporal:Namespace"] = Env.Client.Options.Namespace,
        ["AutoDev:Temporal:PayloadKeyId"] = RunKeys.PayloadKeyId,
        ["AutoDev:Temporal:CurrentPayloadKeyId"] = RunKeys.PayloadKeyId,
        [$"AutoDev:Temporal:PayloadKeys:{RunKeys.PayloadKeyId}"] = Convert.ToBase64String(Keys.PayloadKey),
        ["AutoDev:Artifacts:Store"] = "FileSystem",
        ["AutoDev:Artifacts:LocalRoot"] = ArtifactsRoot,
        ["AutoDev:Artifacts:Environment"] = "local",
        ["Logging:LogLevel:Default"] = "Warning",
        ["Logging:LogLevel:Microsoft.Hosting.Lifetime"] = "Warning",
    };

    private Dictionary<string, string?> WorkerSettings(int port)
    {
        string config = Path.Join(RepoRoot, "config");
        Dictionary<string, string?> settings = Common();
        settings["urls"] = $"http://127.0.0.1:{port}";
        settings[WorkerRoles.Section] = string.Join(',', WorkerRoles.All.Select(r => r.Name));
        settings["AutoDev:Policy:PolicyPath"] = Path.Join(config, "autodev-policy");
        settings["AutoDev:Policy:LocalDirectoryPath"] = Path.Join(config, "local", "directory.yaml");
        settings["AutoDev:Llm:ConfigPath"] = Path.Join(config, "autodev-config");
        settings["AutoDev:Llm:Client"] = "Scripted";
        settings["AutoDev:Llm:LocalScriptPath"] = Path.Join(_root.FullName, "model");
        settings["AutoDev:GitHubWriter:BotOrg"] = "ssi-autodev";
        settings["AutoDev:GitHubWriter:Tenant"] = Tenant;
        settings["AutoDev:Agents:Sandbox"] = "Grpc";
        settings["AutoDev:Agents:SandboxControllerEndpoint"] = $"http://127.0.0.1:{port}";
        settings["AutoDev:Agents:RunTokenKeyBase64"] = Keys.RunTokenKey;
        settings["AutoDev:Sandbox:Provisioner"] = "Local";
        settings["AutoDev:Sandbox:RepoSource"] = "Local";
        settings[$"AutoDev:Sandbox:LocalRepos:{TimekeepingRepo.Repo.FullName()}"] = Repo.Path;
        settings["AutoDev:Sandbox:RunTokenKey"] = Keys.RunTokenKey;
        settings["AutoDev:Sandbox:BundleCacheRoot"] = Path.Join(_root.FullName, "bundles");
        settings["AutoDev:Sandbox:LocalRoot"] = Path.Join(_root.FullName, "sandboxes");
        settings["AutoDev:Sandbox:SandboxdAssemblyPath"] = Path.Join(AppContext.BaseDirectory, "AutoDev.Sandbox.Daemon.dll");
        settings["AutoDev:Sandbox:ReaperEnabled"] = "false";
        // The configured principal directory (UPNs for commit trailers and provenance, GitHub logins for reviewers).
        foreach ((string oid, string name) in new[] { (RequesterOid, "requester"), (ApproverOid, "approver"), (CaseOwnerOid, "case-owner") })
        {
            settings[$"AutoDev:Directory:Principals:{oid}:EntraOid"] = oid;
            settings[$"AutoDev:Directory:Principals:{oid}:Upn"] = $"{name}@example.invalid";
            settings[$"AutoDev:Directory:Principals:{oid}:GitHubLogin"] = $"{name}-gh";
        }
        // The workflows' trusted keys: GetTrustedKeys (AutoDev:Control) and the gate snapshot (AutoDev:Policy), as the AppHost maps them.
        DateTimeOffset now = DateTimeOffset.UtcNow;
        for (int i = 0; i < Keys.TrustedByWorkflows.Count; i++)
        {
            SigningKey key = Keys.TrustedByWorkflows[i];
            foreach (string prefix in new[] { $"AutoDev:Control:TrustedKeys:{i}", $"AutoDev:Policy:TrustedKeys:{Tenant}:{i}" })
            {
                settings[$"{prefix}:KeyId"] = key.KeyId;
                settings[$"{prefix}:Purpose"] = key.Purpose.ToString();
                settings[$"{prefix}:PublicKeySpki"] = key.PublicKeySpki;
                settings[$"{prefix}:NotBefore"] = now.AddDays(-1).ToString("O");
                settings[$"{prefix}:NotAfter"] = now.AddDays(30).ToString("O");
            }
        }
        return settings;
    }

    private Dictionary<string, string?> SignerSettings()
    {
        Dictionary<string, string?> settings = Edge();
        settings["AutoDev:ApprovalSigner:Tenant"] = Tenant;
        settings["AutoDev:Portal:Oidc:ClientId"] = PortalClientId;
        settings["AutoDev:Portal:Oidc:LocalDevSigningKey"] = Convert.ToBase64String(Keys.PortalDevKey);
        settings[$"AutoDev:Directory:LocalSlackUsers:{DevMessagesEndpoint.Workspace}/{ApproverSlackId}"] = ApproverOid;
        settings[$"AutoDev:Directory:LocalRoles:{ApproverOid}:0"] = "PlanApprover";
        settings[$"AutoDev:Directory:LocalRoles:{ApproverOid}:1"] = "TechLead";
        foreach ((string key, string? value) in Keys.ActorToken.PrivateSettings()) settings[key] = value;
        return settings;
    }

    private Dictionary<string, string?> IngressSettings(string signer)
    {
        Dictionary<string, string?> settings = Edge();
        settings["AutoDev:Ingress:Tenant"] = Tenant;
        settings["AutoDev:ApprovalSigner:Client:BaseUrl"] = signer;
        return settings;
    }

    private Dictionary<string, string?> DispatcherSettings()
    {
        Dictionary<string, string?> settings = Edge();
        settings["AutoDev:Dispatcher:Tenant"] = Tenant;
        settings["AutoDev:Dispatcher:IdleDelayMin"] = "00:00:00.050";
        settings["AutoDev:Dispatcher:IdleDelayMax"] = "00:00:00.250";
        settings[$"AutoDev:Directory:LocalSlackUsers:{DevMessagesEndpoint.Workspace}/{RequesterSlackId}"] = RequesterOid;
        foreach ((string key, string? value) in Keys.SignalEnvelope.PrivateSettings()) settings[key] = value;
        return settings;
    }

    private Dictionary<string, string?> Edge()
    {
        Dictionary<string, string?> settings = Common();
        settings["urls"] = "http://127.0.0.1:0";
        settings["AutoDev:Slack:SigningSecret"] = SlackSigningSecret;
        settings["AutoDev:Slack:AllowedAppIds:0"] = SlackAppId;
        settings["AutoDev:Slack:AllowedTeamIds:0"] = DevMessagesEndpoint.Workspace;
        return settings;
    }

    private static string[] Args(Dictionary<string, string?> settings) => [.. settings.Select(s => $"--{s.Key}={s.Value}")];

    // ---- What the tests drive and observe ----

    /// <summary>The fake Slack channel of the integrations role.</summary>
    public FakeChatChannel Slack => Workers.Services.GetServices<IChatChannel>().OfType<FakeChatChannel>().Single(c => c.Platform == Contracts.Model.ChatPlatform.Slack);

    public FakeGitHub GitHub => Workers.Services.GetRequiredService<FakeGitHub>();

    /// <summary>A Slack mention by the requester, through ingress (<c>POST /dev/messages</c>); returns the thread key.</summary>
    public async Task<string> PostSlackMessageAsync(string text)
    {
        using HttpResponseMessage response = await IngressHttp.PostAsJsonAsync("/dev/messages",
            new DevMessage(text, RequesterSlackId, CasesChannel), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        DevMessageAck ack = (await response.Content.ReadFromJsonAsync<DevMessageAck>(TestContext.Current.CancellationToken))!;
        return ack.ThreadKey;
    }

    /// <summary>The case the dispatcher opened for <paramref name="threadKey"/>.</summary>
    public async Task<WorkflowHandle<CaseWorkflow>> CaseForThreadAsync(string threadKey)
    {
        ICaseThreadStore threads = Dispatcher.Services.GetRequiredService<ICaseThreadStore>();
        string? caseId = null;
        await WaitUntilAsync(async () => (caseId = (await threads.FindByThreadAsync(threadKey))?.CaseId) is not null, "the dispatcher to open a case");
        return Client.GetWorkflowHandle<CaseWorkflow>(WorkflowIds.Case(caseId!));
    }

    /// <summary>Polls <c>GetStatus</c> until <paramref name="done"/> holds.</summary>
    public static async Task<CaseStatus> WaitForAsync(WorkflowHandle<CaseWorkflow> handle, Func<CaseStatus, bool> done, string what)
    {
        CaseStatus? last = null;
        try
        {
            await WaitUntilAsync(async () =>
            {
                try
                {
                    last = await handle.QueryAsync(wf => wf.GetStatus());
                }
                catch (Temporalio.Exceptions.RpcException)
                {
                    return false;                                          // not started yet, or between continue-as-new runs
                }
                return done(last);
            }, what);
        }
        catch (TimeoutException e)
        {
            throw new TimeoutException($"{e.Message}; last state {last?.State} (prior {last?.PriorState}, gate {last?.OpenGateKind}, park {last?.ParkReason})", e);
        }
        return last!;
    }

    public static async Task WaitUntilAsync(Func<Task<bool>> done, string what)
    {
        DateTime until = DateTime.UtcNow + PollFor;
        while (DateTime.UtcNow < until)
        {
            if (await done()) return;
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException($"Timed out waiting for {what}");
    }

    private async Task<IHost> StartAsync(IHost host)
    {
        _hosts.Add(host);
        await host.StartAsync(TestContext.Current.CancellationToken);
        return host;
    }

    private static string Address(IHost host) =>
        host.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First().TrimEnd('/');

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Join(dir.FullName, "AutoDev.sln"))) return dir.FullName;
        }
        throw new InvalidOperationException("AutoDev.sln not found above the test output folder");
    }

    public async ValueTask DisposeAsync()
    {
        IngressHttp?.Dispose();
        // Edge first, so nothing new reaches Temporal while the workers stop.
        for (int i = _hosts.Count - 1; i >= 0; i--)
        {
            try
            {
                await _hosts[i].StopAsync(CancellationToken.None);
            }
            finally
            {
                if (_hosts[i] is IAsyncDisposable async) await async.DisposeAsync();
                else _hosts[i].Dispose();
            }
        }
        await Env.ShutdownAsync();
        try
        {
            _root.Delete(recursive: true);
        }
        catch (IOException)
        {
            // A sandbox process may still hold a file; the OS temp folder is cleaned later.
        }
    }

    private sealed record DevMessageAck(string Key, string ThreadKey);
}
