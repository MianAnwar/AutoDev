using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AutoDev.Hosts.Workers;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AutoDev.Hosts.Workers.SmokeTests;

/// <summary>
/// DI smoke tests for every worker role (spec Sections 3.1 and 10.1). Not compiled into the executable: a test project links
/// this folder (<c>&lt;Compile Include="..\..\src\AutoDev.Hosts.Workers\SmokeTests\*.cs" /&gt;</c>) and references the
/// Hosts.Workers project. Nothing here connects to Temporal: the host is built, never started.
/// </summary>
public sealed class WorkerRoleSmokeTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string RunTokenKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private static readonly string[] TemporalArgs = ["--AutoDev:Temporal:Host=localhost:7233", "--AutoDev:Temporal:Namespace=default"];

    public static TheoryData<string> Roles => [.. WorkerRoles.All.Select(r => r.Name)];

    [Fact]
    public void Every_catalog_interface_is_hosted_by_exactly_one_role_on_its_queue() =>
        Assert.Empty(WorkerRoles.CatalogMismatches());

    [Theory]
    [MemberData(nameof(Roles))]
    public void A_Local_role_validates_and_resolves_every_activity(string role)
    {
        using WebApplication app = WorkerHost.Build(LocalArgs(role));
        Assert.Empty(WorkerSmokeCheck.Run(app.Services));
        HostedRole hosted = Assert.Single(app.Services.GetServices<HostedRole>());
        Assert.Equal(role, hosted.Role.Name);
    }

    [Fact]
    public void Local_mode_can_host_every_role_in_one_process()
    {
        using WebApplication app = WorkerHost.Build(LocalArgs(string.Join(',', WorkerRoles.All.Select(r => r.Name))));
        Assert.Empty(WorkerSmokeCheck.Run(app.Services));
        Assert.Equal(WorkerRoles.All.Count, app.Services.GetServices<HostedRole>().Count());
    }

    [Theory]
    [InlineData("sandbox")]
    [InlineData("verify")]
    public void A_sandbox_role_binds_with_the_PHI_fixture_deny_list_of_its_policy_bundle(string role)
    {
        using WebApplication app = WorkerHost.Build(LocalArgs(role));
        Assert.NotEmpty(app.Services.GetRequiredService<AutoDev.Policy.IPolicySource>().Current.Tools.PhiFixtureDenyList);

        using WebApplication missing = WorkerHost.Build([.. LocalArgs(role), $"--AutoDev:Policy:PolicyPath={Path.Join(RepoRoot, "no-such-policy")}"]);
        Assert.Contains(WorkerSmokeCheck.Run(missing.Services), p => p.Contains("AutoDev:Policy:PolicyPath", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Roles))]
    public void Production_fails_fast_without_the_role_settings(string role)
    {
        string[] args =
        [
            "--AutoDev:Mode=Production", $"--AutoDev:Worker:Roles={role}", "--BUILD_ID=test", .. TemporalArgs,
            "--AutoDev:Temporal:PayloadKeyId=k1", $"--AutoDev:Temporal:PayloadKeys:k1={Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))}",
        ];
        IReadOnlyList<string> problems;
        try
        {
            using WebApplication app = WorkerHost.Build(args);
            problems = WorkerSmokeCheck.Run(app.Services);
        }
        catch (Exception e) when (e is InvalidOperationException or OptionsValidationException)
        {
            problems = [e.Message];
        }
        Assert.NotEmpty(problems);
    }

    [Fact]
    public void Production_runs_exactly_one_role() =>
        Assert.Contains("one role per deployment", Assert.Throws<InvalidOperationException>(() =>
            WorkerHost.Build(["--AutoDev:Mode=Production", "--AutoDev:Worker:Roles=llm,finops"])).Message);

    [Theory]
    [InlineData("llm", "AutoDev:GitHubWriter:App:ClientId")]
    [InlineData("integrations", "AutoDev:FinOps:AdminKey")]
    [InlineData("github-write", "AutoDev:Llm:GatewayUrl")]
    [InlineData("verify", "AutoDev:Agents:RunTokenKeyBase64")]
    [InlineData("agents-explore", "AutoDev:Sandbox:GitHubApp:ClientId")]
    [InlineData("finops", "AutoDev:Chat:SlackBotTokenSecret")]
    public void A_role_refuses_another_pools_credential(string role, string key)
    {
        var e = Assert.Throws<InvalidOperationException>(() => Guard(role, key, production: false, environment: _ => null));
        Assert.Contains(key.Split(':')[1], e.Message);
        Assert.DoesNotContain("secret-value", e.Message);
    }

    [Theory]
    [InlineData("github-write", "AutoDev:GitHubWriter:App:ClientId")]
    [InlineData("llm", "AutoDev:Llm:GatewayUrl")]
    [InlineData("agents-implement", "AutoDev:Llm:GatewayUrl")]
    [InlineData("sandbox", "AutoDev:Sandbox:RunTokenKey")]
    [InlineData("integrations", "AutoDev:Jira:ApiTokenSecret")]
    public void A_role_keeps_its_own_credential(string role, string key) =>
        Guard(role, key, production: true, environment: _ => null);

    [Fact]
    public void Production_refuses_a_Claude_key_in_a_worker()
    {
        var e = Assert.Throws<InvalidOperationException>(() =>
            Guard("llm", "AutoDev:Llm:GatewayUrl", production: true, environment: v => v == "ANTHROPIC_API_KEY" ? "secret-value" : null));
        Assert.Contains("ANTHROPIC_API_KEY", e.Message);
        Assert.DoesNotContain("secret-value", e.Message);
    }

    [Fact]
    public void The_attempt_listener_accepts_only_client_certificates_from_the_runner_ca()
    {
        using RSA caKey = RSA.Create(2048);
        using X509Certificate2 ca = CreateCa("CN=runner-ca", caKey);
        using RSA otherKey = RSA.Create(2048);
        using X509Certificate2 other = CreateCa("CN=other-ca", otherKey);
        var roots = new X509Certificate2Collection { ca };

        using X509Certificate2 runner = Issue(ca, "1.3.6.1.5.5.7.3.2");
        using X509Certificate2 serverOnly = Issue(ca, "1.3.6.1.5.5.7.3.1");
        using X509Certificate2 foreign = Issue(other, "1.3.6.1.5.5.7.3.2");

        Assert.True(AttemptApiListener.ChainsTo(runner, roots));
        Assert.False(AttemptApiListener.ChainsTo(serverOnly, roots));
        Assert.False(AttemptApiListener.ChainsTo(foreign, roots));
    }

    [Fact]
    public void The_server_certificate_is_reread_after_rotation()
    {
        string folder = Directory.CreateTempSubdirectory("autodev-pem-").FullName;
        try
        {
            string cert = Path.Join(folder, "tls.crt"), key = Path.Join(folder, "tls.key");
            WritePem(cert, key, "CN=first");
            var file = new PemCertificateFile(cert, key);
            Assert.Equal("CN=first", file.Current.Subject);

            WritePem(cert, key, "CN=second");
            File.SetLastWriteTimeUtc(cert, DateTime.UtcNow.AddMinutes(1));
            Assert.Equal("CN=second", file.Current.Subject);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Guard(string role, string key, bool production, Func<string, string?> environment)
    {
        IConfiguration config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = "secret-value" }).Build();
        RoleSettingsGuard.Enforce(config, WorkerRoles.FromConfiguration(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [WorkerRoles.Section] = role }).Build()), production, environment);
    }

    // The settings the roles need in Local mode, each only for the roles that may hold it (RoleSettingsGuard); keys are
    // generated per test run.
    private static string[] LocalArgs(string roles)
    {
        string[] names = roles.Split(',');
        List<string> args =
        [
            "--AutoDev:Mode=Local", $"--AutoDev:Worker:Roles={roles}", .. TemporalArgs,
            $"--AutoDev:Policy:PolicyPath={Path.Join(RepoRoot, "config", "autodev-policy")}",
            $"--AutoDev:Policy:LocalDirectoryPath={Path.Join(RepoRoot, "config", "local", "directory.yaml")}",
            $"--AutoDev:Llm:ConfigPath={Path.Join(RepoRoot, "config", "autodev-config")}",
        ];
        if (names.Contains("github-write")) args.AddRange(["--AutoDev:GitHubWriter:BotOrg=ssi-autodev", "--AutoDev:GitHubWriter:Tenant=ssi-core"]);
        if (names.Any(n => n.StartsWith("agents-", StringComparison.Ordinal))) args.Add($"--AutoDev:Agents:RunTokenKeyBase64={RunTokenKey}");
        if (names.Contains("sandbox") || names.Contains("verify"))
        {
            args.AddRange([$"--AutoDev:Sandbox:RunTokenKey={RunTokenKey}", "--AutoDev:Sandbox:ReaperEnabled=false",
                $"--AutoDev:Sandbox:SandboxdAssemblyPath={Path.Join(RepoRoot, "src", "AutoDev.Sandbox.Daemon", "bin", "AutoDev.Sandbox.Daemon.dll")}"]);
        }
        return [.. args];
    }

    private static X509Certificate2 CreateCa(string subject, RSA key)
    {
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
    }

    // The CA certificate from CreateSelfSigned carries its private key, so it can sign directly.
    private static X509Certificate2 Issue(X509Certificate2 ca, string usageOid)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=agent-runner", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(usageOid)], false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddUri(new Uri("spiffe://autodev/ns/autodev/sa/agent-runner-explore"));
        request.CertificateExtensions.Add(san.Build());
        return request.Create(ca, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(30), RandomNumberGenerator.GetBytes(8));
    }

    private static void WritePem(string certPath, string keyPath, string subject)
    {
        using RSA key = RSA.Create(2048);
        using X509Certificate2 cert = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        File.WriteAllText(certPath, cert.ExportCertificatePem());
        File.WriteAllText(keyPath, key.ExportPkcs8PrivateKeyPem());
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (DirectoryInfo? dir = new(start); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Join(dir.FullName, "AutoDev.sln"))) return dir.FullName;
            }
        }
        throw new InvalidOperationException("AutoDev.sln not found above the test output or working folder");
    }
}
