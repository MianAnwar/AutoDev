using System.Net;
using System.Security.Cryptography.X509Certificates;
using AutoDev.Observability;
using AutoDev.Sandbox.Daemon.Execution;
using AutoDev.Sandbox.Daemon.Git;
using AutoDev.Sandbox.Daemon.Security;
using AutoDev.Sandbox.Daemon.Services;
using AutoDev.Sandbox.Daemon.Workspace;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Daemon;

/// <summary>
/// Builds the <c>sandboxd</c> host (spec Section 11.1: "sandboxd gRPC server inside the pod; no credentials"). Outside
/// Local mode it serves only mTLS with a required client certificate from the configured CA; Local mode serves plain
/// HTTP/2 for development and tests. There is no OTLP exporter: the pod has deny-all egress, so it logs JSON to stdout
/// and the callers record the <c>autodev.sandbox.exec</c> spans.
/// </summary>
public static class SandboxdApp
{
    /// <summary>gRPC messages up to 80 MB (patches and changesets are capped at 64 MB).</summary>
    public const int MaxMessageBytes = 80 * 1024 * 1024;

    /// <summary>Builds the application; <paramref name="configure"/> lets tests override configuration.</summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);
        var mode = SandboxdMode.From(builder.Configuration["AutoDev:Mode"]);
        IConfigurationSection section = builder.Configuration.GetSection(SandboxdOptions.Section);
        SandboxdOptions options = section.Get<SandboxdOptions>() ?? new SandboxdOptions();

        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = MaxMessageBytes;
            if (mode.IsLocal)
                kestrel.Listen(IPAddress.Parse(options.LocalListenAddress), options.Port, listen => listen.Protocols = HttpProtocols.Http2);
            else
                kestrel.ListenAnyIP(options.Port, listen =>
                {
                    listen.Protocols = HttpProtocols.Http2;
                    listen.UseHttps(MutualTls(options.Tls));
                });
        });

        builder.Services.AddOptions<SandboxdOptions>().Bind(section)
            .Validate(o => Path.IsPathRooted(o.WorkspaceRoot) && Path.IsPathRooted(o.InboxRoot) && Path.IsPathRooted(o.ScratchRoot), "AutoDev:Sandboxd roots must be absolute")
            .Validate(o => mode.IsLocal || o.SandboxId.Length > 0, "AutoDev:Sandboxd:SandboxId is required outside Local mode")
            .Validate(o => o.ToolPaths.Keys.All(CommandAllowlist.Executables.Contains) && o.ToolPaths.Values.All(Path.IsPathRooted), "AutoDev:Sandboxd:ToolPaths must map allowlisted names to absolute paths")
            .ValidateOnStart();
        builder.Services.AddGrpc(grpc =>
        {
            grpc.MaxReceiveMessageSize = MaxMessageBytes;
            grpc.MaxSendMessageSize = MaxMessageBytes;
            grpc.EnableDetailedErrors = false;
        });
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(mode);
        builder.Services.AddSingleton(sp => new RunBinding(Opt(sp).SandboxId, sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton(sp => new PathGuard(Opt(sp).WorkspaceRoot));
        builder.Services.AddSingleton<CallerIdentity>();
        builder.Services.AddSingleton<EgressProbe>();
        builder.Services.AddSingleton<WorkspaceFiles>();
        builder.Services.AddSingleton<CodeSearch>();
        builder.Services.AddSingleton<GitCli>();
        builder.Services.AddSingleton<WorkspaceGit>();
        builder.Services.AddSingleton<ToolRunner>();
        builder.Services.AddSingleton<SandboxdService>();
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [HealthTags.Live])
            .AddCheck("workspace", () => Directory.Exists(options.WorkspaceRoot) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy(), [HealthTags.Ready]);

        WebApplication app = builder.Build();
        Directory.CreateDirectory(options.ScratchRoot);
        Directory.CreateDirectory(options.InboxRoot);
        app.MapGrpcService<SandboxdService>();
        app.MapAutoDevHealth();
        return app;
    }

    private static SandboxdOptions Opt(IServiceProvider services) => services.GetRequiredService<IOptions<SandboxdOptions>>().Value;

    // TODO(spec §3.2): reload the certificate when the issuer rotates it; pods live at most 2 h, so certificates are
    // issued for longer than a pod's lifetime until then.
    private static HttpsConnectionAdapterOptions MutualTls(SandboxdTlsOptions tls)
    {
        if (tls.CertificatePath is null || tls.KeyPath is null || tls.ClientCaPath is null || tls.ControllerIdentities.Count == 0)
            throw new InvalidOperationException("AutoDev:Sandboxd:Tls (certificate, key, client CA and controller identities) is required outside Local mode");
        var clientCa = new X509Certificate2Collection();
        clientCa.ImportFromPemFile(tls.ClientCaPath);
        return new HttpsConnectionAdapterOptions
        {
            ServerCertificate = X509Certificate2.CreateFromPemFile(tls.CertificatePath, tls.KeyPath),
            ClientCertificateMode = ClientCertificateMode.RequireCertificate,
            ClientCertificateValidation = (certificate, _, _) =>
            {
                using var chain = new X509Chain();
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.AddRange(clientCa);
                // VERIFY(spec §3.2): revocation for short-lived workload certificates (none by default for the mesh CA).
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                return chain.Build(certificate);
            },
        };
    }
}
