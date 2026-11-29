using AutoDev.Observability;
using AutoDev.Sandbox.Controller.Logging;
using AutoDev.Sandbox.Controller.Provisioning;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AutoDev.Sandbox.Controller.Lifecycle;

/// <summary>
/// The TTL reaper (spec Sections 9.1 and 10.7, "leaked sandbox"): every few minutes it deletes labeled sandbox pods whose
/// expiry plus 15 minutes has passed, whatever their run's state, and reports the live pod count. Kubernetes also ends
/// each pod at <c>activeDeadlineSeconds</c>; the reaper removes what remains (and pods that lost their annotation).
/// </summary>
public sealed class SandboxTtlReaper(ISandboxProvisioner provisioner, IOptions<SandboxOptions> options, TimeProvider time, ILogger<SandboxTtlReaper> logger) : BackgroundService
{
    /// <summary>One pass; returns how many sandboxes were deleted.</summary>
    public async Task<int> ReapOnceAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<ProvisionedSandbox> sandboxes = await provisioner.ListAsync(SandboxQuery.All, cancellationToken);
        DateTimeOffset now = time.GetUtcNow();
        int reaped = 0;
        foreach (ProvisionedSandbox sandbox in sandboxes.Where(s => s.ExpiresAt + options.Value.ReaperGrace <= now))
        {
            await provisioner.DeleteAsync(sandbox.SandboxId, cancellationToken);
            ControllerLog.Reaped(logger, sandbox.SandboxId);
            reaped++;
        }
        AutoDevTelemetry.SandboxActive.Record(sandboxes.Count - reaped);
        return reaped;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.ReaperInterval, time);
        try
        {
            do
            {
                try
                {
                    await ReapOnceAsync(stoppingToken);
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    ControllerLog.ReaperFailed(logger, e.GetType().Name);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }
}
