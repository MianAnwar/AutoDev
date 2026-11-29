using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AutoDev.Contracts.Activities;
using AutoDev.Sandbox.Controller;
using AutoDev.Sandbox.Controller.Attempts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace AutoDev.Hosts.Workers;

/// <summary>
/// Serves the sandbox controller's internal attempt API (<c>POST /internal/sandboxes/reacquire</c>, spec Section 5.4 Resume)
/// from the sandbox role. Production has two listeners: plain HTTP on <see cref="WorkerOptions.HealthPort"/> for the
/// kubelet probes, and HTTPS on <see cref="AttemptApiListenerOptions.Port"/> that requires an agent-runner client
/// certificate chaining to <see cref="SandboxOptions.RunnerCaPath"/>; the API answers on that port only (checked on the
/// connection's local port, not the Host header).
/// <see cref="AttemptApiAuthorizer"/> checks the chain and the URI SAN again per request. Local mode has no TLS, and the
/// authorizer admits loopback callers only.
/// </summary>
public static class AttemptApiListener
{
    private const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";
    private static readonly PathString AttemptApiPath = new(SandboxAttemptApi.ReacquirePath);

    /// <summary>Configures the Production listeners; fails start-up without the certificate files or the runner CA.</summary>
    public static void Configure(WebApplicationBuilder builder, bool production)
    {
        if (!production) return;
        WorkerOptions worker = builder.Configuration.GetSection(WorkerOptions.Section).Get<WorkerOptions>() ?? new WorkerOptions();
        AttemptApiListenerOptions api = worker.AttemptApi;
        string? runnerCa = builder.Configuration[$"{SandboxOptions.Section}:{nameof(SandboxOptions.RunnerCaPath)}"];
        if (api.CertificatePemPath is null || api.KeyPemPath is null || runnerCa is null)
            throw new InvalidOperationException("The sandbox role needs AutoDev:Worker:AttemptApi:CertificatePemPath and KeyPemPath and AutoDev:Sandbox:RunnerCaPath in Production");

        var serverCertificate = new PemCertificateFile(api.CertificatePemPath, api.KeyPemPath);
        X509Certificate2Collection roots = LoadRoots(runnerCa);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.ListenAnyIP(worker.HealthPort);
            kestrel.ListenAnyIP(api.Port, listen => listen.UseHttps(https =>
            {
                https.ServerCertificateSelector = (_, _) => serverCertificate.Current;
                https.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
                https.ClientCertificateValidation = (certificate, _, _) => ChainsTo(certificate, roots);
            }));
        });
    }

    /// <summary>Maps the attempt API: reachable on the mTLS port only in Production, on the default listener in Local mode.</summary>
    public static void Map(WebApplication app, bool production)
    {
        if (production)
        {
            int port = app.Configuration.GetSection(WorkerOptions.Section).Get<WorkerOptions>()?.AttemptApi.Port ?? new AttemptApiListenerOptions().Port;
            app.Use((context, next) =>
            {
                if (!context.Request.Path.StartsWithSegments(AttemptApiPath) || context.Connection.LocalPort == port) return next(context);
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            });
        }
        app.MapAutoDevSandboxAttemptApi();
    }

    /// <summary>True when <paramref name="certificate"/> is a client-auth certificate issued under <paramref name="roots"/>.</summary>
    public static bool ChainsTo(X509Certificate2 certificate, X509Certificate2Collection roots)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(roots);
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ClientAuthOid));
        // VERIFY(spec §3.2): revocation for short-lived workload certificates (none by default for the mesh CA), as in AttemptApiAuthorizer.
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(certificate);
    }

    private static X509Certificate2Collection LoadRoots(string path)
    {
        var roots = new X509Certificate2Collection();
        roots.ImportFromPemFile(path);
        return roots.Count > 0 ? roots : throw new InvalidOperationException("AutoDev:Sandbox:RunnerCaPath holds no certificate");
    }
}
