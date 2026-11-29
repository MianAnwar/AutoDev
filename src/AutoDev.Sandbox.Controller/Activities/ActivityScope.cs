using Temporalio.Activities;

namespace AutoDev.Sandbox.Controller.Activities;

/// <summary>
/// The running activity's context when there is one (Temporal worker) and safe defaults otherwise (direct calls in
/// tests and the verify runner's internal sandbox calls).
/// </summary>
public static class ActivityScope
{
    /// <summary>Background heartbeat period: well inside the 30 s heartbeat timeout of <c>SandboxAcquire</c> (spec Section 10.6).</summary>
    public static readonly TimeSpan HeartbeatPeriod = TimeSpan.FromSeconds(10);

    /// <summary>The activity's cancellation token (heartbeat timeout, workflow cancel, K3).</summary>
    public static CancellationToken CancellationToken => ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : CancellationToken.None;

    /// <summary>The activity attempt (1 outside an activity).</summary>
    public static int Attempt => ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.Info.Attempt : 1;

    /// <summary>The workflow ID and run ID for artifact manifests, when running as an activity.</summary>
    public static (string? WorkflowId, string? RunId) Workflow =>
        ActivityExecutionContext.HasCurrent ? (ActivityExecutionContext.Current.Info.WorkflowId, ActivityExecutionContext.Current.Info.WorkflowRunId) : (null, null);

    /// <summary>
    /// Runs <paramref name="body"/> while heartbeating every 10 s with a step name (never content), so a long restore or
    /// test run never trips the heartbeat timeout.
    /// </summary>
    public static async Task<T> WithHeartbeatsAsync<T>(string step, Func<CancellationToken, Task<T>> body)
    {
        CancellationToken cancellationToken = CancellationToken;
        if (!ActivityExecutionContext.HasCurrent) return await body(cancellationToken);
        ActivityExecutionContext context = ActivityExecutionContext.Current;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task heartbeats = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(HeartbeatPeriod);
            try
            {
                do context.Heartbeat(step);
                while (await timer.WaitForNextTickAsync(stop.Token));
            }
            catch (OperationCanceledException)
            {
                // The body finished (or the activity was cancelled).
            }
        }, CancellationToken.None);
        try
        {
            return await body(cancellationToken);
        }
        finally
        {
            await stop.CancelAsync();
            await heartbeats;
        }
    }
}
