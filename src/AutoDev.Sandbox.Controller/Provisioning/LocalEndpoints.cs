using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>Helpers for local <c>sandboxd</c> launchers: a free loopback port and a readiness wait over HTTP/2.</summary>
public static class LocalEndpoints
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(60);

    /// <summary>A free TCP port on the loopback interface.</summary>
    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>Waits until <c>{endpoint}/healthz</c> answers over HTTP/2 prior knowledge, or <paramref name="exited"/> reports a crash.</summary>
    public static async Task WaitHealthyAsync(string endpoint, Func<bool> exited, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { DefaultRequestVersion = HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact };
        var elapsed = Stopwatch.StartNew();
        while (elapsed.Elapsed < StartupTimeout)
        {
            if (exited()) throw new InvalidOperationException("sandboxd exited during start-up");
            try
            {
                using HttpResponseMessage response = await http.GetAsync(new Uri(endpoint + "/healthz"), cancellationToken);
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }
            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
        }
        throw new TimeoutException("sandboxd did not become healthy in time");
    }
}
