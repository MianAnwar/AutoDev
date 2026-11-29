using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using AutoDev.Contracts.Security;
using AutoDev.Sandbox.Protocol;
using Grpc.Net.Client;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Client;

/// <summary>
/// Opens <see cref="SandboxdSession"/>s: one gRPC channel per sandbox endpoint, mTLS with the controller's client
/// certificate (spec Section 3.2 Z4), and the per-run token derived from the shared key with <c>SandboxRunTokens</c>.
/// Plain HTTP/2 endpoints are accepted only in Local mode.
/// </summary>
public sealed class SandboxdConnector(IOptions<SandboxOptions> options, IRunTokenKeyProvider keys, bool allowPlainHttp) : IDisposable
{
    /// <summary>Matches <c>sandboxd</c>'s 80 MB message limit (patches and changesets are capped at 64 MB).</summary>
    public const int MaxMessageBytes = 80 * 1024 * 1024;

    private readonly ConcurrentDictionary<string, GrpcChannel> _channels = new(StringComparer.Ordinal);
    private readonly Lazy<(X509Certificate2 Client, X509Certificate2Collection Ca)> _tls = new(() => LoadTls(options.Value));

    /// <summary>A session for (<paramref name="sandboxId"/>, <paramref name="runId"/>, <paramref name="attempt"/>).</summary>
    public async Task<SandboxdSession> OpenAsync(string endpoint, string sandboxId, string runId, int attempt, CancellationToken cancellationToken)
    {
        byte[] key = await keys.GetKeyAsync(cancellationToken);
        string token = SandboxRunTokens.Derive(key, sandboxId, runId, attempt);
        GrpcChannel channel = _channels.GetOrAdd(endpoint, CreateChannel);
        return new SandboxdSession(new Sandboxd.SandboxdClient(channel), sandboxId, runId, attempt, token);
    }

    /// <summary>Drops the channel of a released sandbox.</summary>
    public void Forget(string endpoint)
    {
        if (_channels.TryRemove(endpoint, out GrpcChannel? channel)) channel.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (GrpcChannel channel in _channels.Values) channel.Dispose();
        _channels.Clear();
    }

    private GrpcChannel CreateChannel(string endpoint)
    {
        var channelOptions = new GrpcChannelOptions { MaxReceiveMessageSize = MaxMessageBytes, MaxSendMessageSize = MaxMessageBytes };
        if (endpoint.StartsWith("http://", StringComparison.Ordinal))
        {
            if (!allowPlainHttp) throw new InvalidOperationException("Plain-HTTP sandboxd endpoints are allowed only in Local mode");
            return GrpcChannel.ForAddress(endpoint, channelOptions);
        }

        (X509Certificate2 client, X509Certificate2Collection ca) = _tls.Value;
        channelOptions.HttpHandler = new SocketsHttpHandler
        {
            EnableMultipleHttp2Connections = true,
            SslOptions = new SslClientAuthenticationOptions
            {
                ClientCertificates = new X509CertificateCollection { client },
                // VERIFY(spec §3.2): pods are reached by IP, so the host name is not checked; the chain must lead to the
                // sandbox CA. Pin the per-pod URI SAN once the issuer's SAN format is settled.
                RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate is X509Certificate2 server && Chains(server, ca),
            },
        };
        return GrpcChannel.ForAddress(endpoint, channelOptions);
    }

    private static bool Chains(X509Certificate2 certificate, X509Certificate2Collection ca)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.AddRange(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(certificate);
    }

    private static (X509Certificate2, X509Certificate2Collection) LoadTls(SandboxOptions options)
    {
        if (options.ClientCertificatePath is null || options.ClientKeyPath is null || options.ServerCaPath is null)
            throw new InvalidOperationException("AutoDev:Sandbox client certificate, key and server CA are required for mTLS");
        var ca = new X509Certificate2Collection();
        ca.ImportFromPemFile(options.ServerCaPath);
        return (X509Certificate2.CreateFromPemFile(options.ClientCertificatePath, options.ClientKeyPath), ca);
    }
}
