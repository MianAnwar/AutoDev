using AutoDev.Data.KillSwitches;

namespace AutoDev.Portal.Actions;

/// <summary>
/// Deletes expired resume assertions from the shared store (spec Section 8.7). Their tokens live at most 5 minutes; a lifted
/// pause clears its own at once, so this only removes assertions that no second person ever matched.
/// </summary>
public sealed class ResumeAssertionPurger(IResumeAssertionStore assertions, TimeProvider time, ILogger<ResumeAssertionPurger> logger) : BackgroundService
{
    /// <summary>How often the purge runs.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await assertions.PurgeExpiredAsync(time.GetUtcNow(), stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                PortalLog.PurgeFailed(logger, Observability.ErrorCodes.For(e));
            }
        }
    }
}
