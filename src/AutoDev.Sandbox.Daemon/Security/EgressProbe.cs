using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Daemon.Security;

/// <summary>
/// Reports whether deny-all egress is in force, for <c>Status.egress_locked</c>: a TCP connect to the NuGet mirror must
/// fail (spec Sections 3.1 and 11.6). The controller removes the mirror-egress label after restore and then waits for
/// this probe before the agent's first turn. Without a configured probe target the answer is false (unknown).
/// </summary>
public sealed class EgressProbe(IOptions<SandboxdOptions> options)
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    /// <summary>True when the mirror is unreachable.</summary>
    public async Task<bool> IsLockedAsync(CancellationToken cancellationToken)
    {
        string? target = options.Value.EgressProbe;
        int colon = target?.LastIndexOf(':') ?? -1;
        if (target is null || colon <= 0 || !int.TryParse(target.AsSpan(colon + 1), out int port)) return false;
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            await client.ConnectAsync(target[..colon], port, timeout.Token);
            return false;
        }
        catch (Exception e) when (e is SocketException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return true; // name resolution failed, or the connect was refused or timed out: egress is locked
        }
    }
}
