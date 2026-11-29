using System.Security.Cryptography.X509Certificates;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// The agent runner's mTLS client handler, shared by the <c>sandboxd</c> channels and the controller's attempt API
/// (spec Sections 3.1 and 9.1).
/// VERIFY(spec §3.1): the client certificate comes from the agent-runner pod identity; until the issuance path is
/// confirmed it is loaded from the PEM files named in <c>AutoDev:Agents</c>.
/// </summary>
internal static class MtlsHandler
{
    /// <summary>A handler that presents the configured client certificate, when one is configured.</summary>
    public static SocketsHttpHandler Create(AgentOptions options)
    {
        var handler = new SocketsHttpHandler();
        if (options.ClientCertificatePemPath is { } cert && options.ClientKeyPemPath is { } key)
            handler.SslOptions.ClientCertificates = new X509CertificateCollection { X509Certificate2.CreateFromPemFile(cert, key) };
        return handler;
    }
}
