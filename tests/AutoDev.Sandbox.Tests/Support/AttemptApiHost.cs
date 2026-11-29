using System.Net;
using System.Net.Http.Json;
using AutoDev.Contracts.Activities;
using AutoDev.Sandbox.Controller.Attempts;
using AutoDev.Sandbox.Controller.Lifecycle;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AutoDev.Sandbox.Tests.Support;

/// <summary>
/// The controller's attempt API (<see cref="SandboxAttemptEndpoints.MapAutoDevSandboxAttemptApi"/>) on a real Kestrel
/// listener on a free loopback port, over plain HTTP. Tests call it the way the agent-runner does: an ordinary
/// <see cref="HttpClient"/> posting JSON with the <c>System.Net.Http.Json</c> defaults.
/// </summary>
public sealed class AttemptApiHost : IAsyncDisposable
{
    private readonly WebApplication _app;

    private AttemptApiHost(WebApplication app, Uri address) => (_app, Client) = (app, new HttpClient { BaseAddress = address });

    /// <summary>A client for the listener.</summary>
    public HttpClient Client { get; }

    /// <summary>Starts the API over <paramref name="lifecycle"/>, admitting callers through <paramref name="authorizer"/>.</summary>
    public static async Task<AttemptApiHost> StartAsync(SandboxLifecycle lifecycle, AttemptApiAuthorizer authorizer, CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(lifecycle);
        builder.Services.AddSingleton(authorizer);
        WebApplication app = builder.Build();
        app.MapAutoDevSandboxAttemptApi();
        await app.StartAsync(cancellationToken);
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new AttemptApiHost(app, new Uri(address));
    }

    /// <summary><c>POST /internal/sandboxes/reacquire</c> with <paramref name="request"/> as JSON.</summary>
    public Task<HttpResponseMessage> ReacquireAsync(SandboxReacquireRequest request, CancellationToken cancellationToken) =>
        Client.PostAsJsonAsync(SandboxAttemptApi.ReacquirePath, request, cancellationToken);

    /// <summary>Posts a raw body (malformed or oversized requests).</summary>
    public Task<HttpResponseMessage> PostRawAsync(string json, CancellationToken cancellationToken) =>
        Client.PostAsync(SandboxAttemptApi.ReacquirePath, new StringContent(json, System.Text.Encoding.UTF8, "application/json"), cancellationToken);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
