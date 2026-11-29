using System.Collections.Concurrent;
using AutoDev.Contracts.Activities;
using AutoDev.Sandbox.Protocol;
using Grpc.Net.Client;
using Microsoft.Extensions.Options;

namespace AutoDev.Agents.Sandbox;

/// <summary>
/// Opens mTLS gRPC channels to <c>sandboxd</c> (spec Sections 3.1 and 9.1), one per pod endpoint, with the client
/// certificate of <see cref="MtlsHandler"/>.
/// </summary>
public sealed class GrpcSandboxGatewayFactory(IOptions<AgentOptions> options) : ISandboxGatewayFactory, IDisposable
{
    private readonly ConcurrentDictionary<string, GrpcChannel> _channels = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public ISandboxGateway For(SandboxLease lease) =>
        new GrpcSandboxGateway(new Sandboxd.SandboxdClient(_channels.GetOrAdd(lease.Endpoint, Open)));

    private GrpcChannel Open(string endpoint) =>
        GrpcChannel.ForAddress(endpoint, new GrpcChannelOptions { HttpHandler = MtlsHandler.Create(options.Value) });

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (GrpcChannel channel in _channels.Values) channel.Dispose();
    }
}
