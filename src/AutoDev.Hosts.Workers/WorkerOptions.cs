namespace AutoDev.Hosts.Workers;

/// <summary>
/// Host settings bound from <c>AutoDev:Worker</c>. The roles themselves are read by <see cref="WorkerRoles.FromConfiguration"/>.
/// No secrets: the attempt API's certificate is a mounted PEM file (cert-manager CSI driver in Production).
/// </summary>
public sealed class WorkerOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Worker";

    /// <summary>Overrides every hosted role's activity slots (spec Section 10.1 sets the defaults).</summary>
    public int? MaxConcurrentActivities { get; set; }

    /// <summary>Production sandbox role: the plain-HTTP port for <c>/healthz</c>, <c>/readyz</c> and nothing else.</summary>
    public int HealthPort { get; set; } = 8080;

    /// <summary>The sandbox role's internal attempt API listener (spec Section 5.4 Resume).</summary>
    public AttemptApiListenerOptions AttemptApi { get; set; } = new();
}

/// <summary>The mTLS listener of <c>POST /internal/sandboxes/reacquire</c> in Production (spec Sections 3.2 Z4 and 5.4).</summary>
public sealed class AttemptApiListenerOptions
{
    /// <summary>The HTTPS port; only the agent-runner pods may reach it (ingress policy in <c>deploy/</c>).</summary>
    public int Port { get; set; } = 8443;

    /// <summary>The server certificate (PEM), reloaded when the file changes.</summary>
    public string? CertificatePemPath { get; set; }

    /// <summary>The server certificate's private key (PEM).</summary>
    public string? KeyPemPath { get; set; }
}
