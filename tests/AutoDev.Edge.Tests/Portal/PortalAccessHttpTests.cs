using System.Net;
using System.Security.Cryptography;
using System.Text;
using AutoDev.Contracts;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Audit;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Gates;
using AutoDev.Contracts.Model;
using AutoDev.Data.Artifacts;
using AutoDev.Data.Cases;
using AutoDev.Data.Ledger;
using AutoDev.Edge.Security.Temporal;
using AutoDev.Edge.Tests.Dispatcher;
using AutoDev.Portal;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace AutoDev.Edge.Tests.Portal;

/// <summary>
/// The portal over real HTTP (Kestrel on a loopback port, the Local mode dev sign-in with configured roles):
/// <list type="bullet">
/// <item>security-sensitive cases fail closed (review finding SEC-6): hidden from <c>/cases</c> and <c>/approvals</c>, and their
/// dossier, artifacts and Glass Box timeline refused, for everyone but SEC;</item>
/// <item>the gate page asks for what the gate needs (SEC-7, FUNC-1): step-up from the gate, the acknowledgements, the new cap.</item>
/// </list>
/// </summary>
public sealed class PortalAccessHttpTests : IAsyncDisposable
{
    private const string Tenant = "ssi-core";
    private const string OpenCase = "AD-2026-000101";
    private const string SensitiveCase = "AD-2026-000777";
    private const string UnknownCase = "AD-2026-000999";
    private const string SensitiveJiraKey = "APPSEC-4242";
    private const string SensitiveLedgerAction = "test.sensitive_event";

    private readonly FakeEdgeWorkflowClient _temporal = new();
    private readonly List<WebApplication> _apps = [];
    private readonly List<HttpClient> _clients = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cases_hides_security_sensitive_cases_from_everyone_but_sec()
    {
        HttpClient member = await StartAsync(nameof(ActorRole.PlanApprover), nameof(ActorRole.EngineeringManager));
        string html = await GetAsync(member, "/cases");
        Assert.Contains(OpenCase, html, StringComparison.Ordinal);
        Assert.DoesNotContain(SensitiveCase, html, StringComparison.Ordinal);

        HttpClient sec = await StartAsync(nameof(ActorRole.SecurityChampion));
        Assert.Contains(SensitiveCase, await GetAsync(sec, "/cases"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approvals_hides_security_sensitive_gates_from_everyone_but_sec()
    {
        HttpClient member = await StartAsync(nameof(ActorRole.PlanApprover));
        string html = await GetAsync(member, "/approvals");
        Assert.Contains(OpenCase, html, StringComparison.Ordinal);
        Assert.DoesNotContain(SensitiveCase, html, StringComparison.Ordinal);

        HttpClient sec = await StartAsync(nameof(ActorRole.SecurityChampion));
        Assert.Contains(SensitiveCase, await GetAsync(sec, "/approvals"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_dossier_of_a_security_sensitive_case_is_refused_to_everyone_but_sec()
    {
        HttpClient member = await StartAsync(nameof(ActorRole.PlanApprover), nameof(ActorRole.PlatformOnCall));
        string refused = await GetAsync(member, $"/cases/{SensitiveCase}");
        Assert.Contains("You do not have access to this case.", refused, StringComparison.Ordinal);
        Assert.DoesNotContain(SensitiveJiraKey, refused, StringComparison.Ordinal);
        Assert.Contains(OpenCase, await GetAsync(member, $"/cases/{OpenCase}"), StringComparison.Ordinal);

        HttpClient sec = await StartAsync(nameof(ActorRole.SecurityChampion));
        Assert.Contains(SensitiveJiraKey, await GetAsync(sec, $"/cases/{SensitiveCase}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_case_whose_status_cannot_be_read_is_refused_unless_sec()
    {
        HttpClient member = await StartAsync(nameof(ActorRole.PlanApprover));
        Assert.Contains("You do not have access to this case.", await GetAsync(member, $"/cases/{UnknownCase}"), StringComparison.Ordinal);

        HttpClient sec = await StartAsync(nameof(ActorRole.SecurityChampion));
        Assert.Contains("No such case.", await GetAsync(sec, $"/cases/{UnknownCase}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_glass_box_timeline_of_a_security_sensitive_case_is_refused_to_everyone_but_sec()
    {
        HttpClient member = await StartAsync(nameof(ActorRole.PlanApprover));
        string refused = await GetAsync(member, $"/cases/{SensitiveCase}/timeline");
        Assert.Contains("You do not have access to this case.", refused, StringComparison.Ordinal);
        Assert.DoesNotContain(SensitiveLedgerAction, refused, StringComparison.Ordinal);

        HttpClient sec = await StartAsync(nameof(ActorRole.SecurityChampion));
        Assert.Contains(SensitiveLedgerAction, await GetAsync(sec, $"/cases/{SensitiveCase}/timeline"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_artifact_of_a_security_sensitive_case_is_refused_to_everyone_but_sec()
    {
        HttpClient member = await StartAsync(nameof(ActorRole.PlanApprover));
        string artifactId = await PutArtifactAsync(_apps[^1], SensitiveCase);
        string refused = await GetAsync(member, $"/artifacts/{artifactId}");
        Assert.Contains("You do not have access to this artifact", refused, StringComparison.Ordinal);
        Assert.DoesNotContain(ArtifactTypes.InvestigationReport, refused, StringComparison.Ordinal);

        HttpClient sec = await StartAsync(nameof(ActorRole.SecurityChampion));
        string secArtifact = await PutArtifactAsync(_apps[^1], SensitiveCase);
        Assert.Contains(ArtifactTypes.InvestigationReport, await GetAsync(sec, $"/artifacts/{secArtifact}"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_gate_page_asks_for_step_up_option_and_acknowledgements_from_the_gate_view()
    {
        _temporal.Gates[WorkflowIds.Gate(OpenCase, 1)] = Gate(OpenCase, GateKind.PlanApproval) with
        {
            RequiresStepUp = true,
            RequiredAuthContext = "c2",
            OverlapAcknowledgementRequired = true,
            QuarantineAcknowledgementRequired = true,
        };
        HttpClient member = await StartAsync(nameof(ActorRole.PlanApprover));

        string html = await GetAsync(member, $"/cases/{OpenCase}/gates/1?decision=Approve");

        Assert.Contains("Required: step-up sign-in and a written reason", html, StringComparison.Ordinal);
        Assert.Contains("name=\"Option\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"OverlapAcknowledged\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"QuarantineAcknowledged\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"NewCapUsd\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_budget_extension_page_asks_for_a_new_cap_and_no_acknowledgement_it_does_not_need()
    {
        _temporal.Gates[WorkflowIds.Gate(OpenCase, 1)] = Gate(OpenCase, GateKind.BudgetExtension) with
        {
            Budget = new BudgetRequestInfo(18.40m, 4.10m, 10m, 20m, 20m),
        };
        HttpClient member = await StartAsync(nameof(ActorRole.EngineeringManager));

        string html = await GetAsync(member, $"/cases/{OpenCase}/gates/1?decision=Approve");

        Assert.Contains("name=\"NewCapUsd\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"30.00\"", html, StringComparison.Ordinal);
        Assert.Contains("Not required", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"OverlapAcknowledged\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"Option\"", html, StringComparison.Ordinal);
    }

    private static GateView Gate(string caseId, GateKind kind) =>
        new(WorkflowIds.Gate(caseId, 1), kind, GateStatus.Open, "nonce-1", 1, new string('a', 64), DateTimeOffset.UtcNow.AddHours(-1), 0, []);

    /// <summary>Starts a portal whose dev user holds <paramref name="roles"/>, with one open case and one security-sensitive case.</summary>
    private async Task<HttpClient> StartAsync(params string[] roles)
    {
        List<string> args =
        [
            "--urls=http://127.0.0.1:0",
            "--AutoDev:Mode=Local",
            $"--AutoDev:Portal:Tenant={Tenant}",
            "--AutoDev:Portal:DevUser:Oid=0b1c2d3e-0000-4000-8000-0000000000d1",
            $"--AutoDev:Portal:Oidc:LocalDevSigningKey={Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))}",
            "--AutoDev:Portal:Oidc:ClientId=autodev-portal-test",
            "--AutoDev:ApprovalSigner:Client:BaseUrl=http://127.0.0.1:9/",
        ];
        args.AddRange(roles.Select((role, i) => $"--AutoDev:Portal:DevUser:Roles:{i}={role}"));
        WebApplication app = PortalApp.Build([.. args], builder => builder.Services.AddSingleton<IEdgeWorkflowClient>(_temporal));
        _apps.Add(app);
        await app.StartAsync(Ct);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        ICaseReadModel cases = app.Services.GetRequiredService<ICaseReadModel>();
        await cases.UpsertAsync(Status(OpenCase, sensitive: false), now, Ct);
        await cases.UpsertAsync(Status(SensitiveCase, sensitive: true), now, Ct);
        _temporal.Statuses[SensitiveCase] = Status(SensitiveCase, sensitive: true);
        _temporal.Statuses[OpenCase] = Status(OpenCase, sensitive: false);
        await app.Services.GetRequiredService<ILedgerStore>().AppendAsync(new LedgerEventInput(Tenant, SensitiveCase, "evt-1", ActorKind.System,
            "autodev", SensitiveLedgerAction, WorkflowIds.Case(SensitiveCase), null, null, null, null, now, LedgerEventClass.Case), Ct);

        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var client = new HttpClient { BaseAddress = new Uri(address) };
        _clients.Add(client);
        return client;
    }

    private static CaseStatus Status(string caseId, bool sensitive) => new()
    {
        CaseId = caseId,
        Tenant = Tenant,
        State = CaseStateName.AwaitingApproval,
        Tier = RiskTier.Medium,
        SecuritySensitive = sensitive,
        JiraKey = sensitive ? SensitiveJiraKey : "TK-1",
        OpenGateId = WorkflowIds.Gate(caseId, 1),
        OpenGateKind = GateKind.PlanApproval,
    };

    private static async Task<string> PutArtifactAsync(WebApplication app, string caseId)
    {
        var scope = new ArtifactScope(Tenant, caseId, DateTimeOffset.UtcNow.AddHours(-2), "10-investigate", "a1");
        StoredArtifact stored = await app.Services.GetRequiredService<IArtifactStore>().PutAsync(new ArtifactWrite(scope, ArtifactTypes.InvestigationReport,
            new ManifestProducer("agent", "investigator", "1"), DateTimeOffset.UtcNow), Encoding.UTF8.GetBytes("{\"summary\":\"x\"}"), Ct);
        return stored.Ref.Id;
    }

    private static async Task<string> GetAsync(HttpClient http, string path)
    {
        using HttpResponseMessage response = await http.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (HttpClient client in _clients) client.Dispose();
        foreach (WebApplication app in _apps)
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
