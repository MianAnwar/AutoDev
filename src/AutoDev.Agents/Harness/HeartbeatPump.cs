namespace AutoDev.Agents.Harness;

/// <summary>
/// Heartbeats from a background task every 30 s for the whole activity (spec Section 5.4), including during model
/// streams and long tool calls, so a 10-minute <c>run_command</c> never trips the 3-minute heartbeat timeout. The
/// details always point at the latest checkpoint.
/// </summary>
public sealed class HeartbeatPump : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private object? _details;

    /// <summary>Starts heartbeating through <paramref name="beat"/>.</summary>
    public HeartbeatPump(Action<object?> beat, TimeSpan period, TimeProvider time, object? initialDetails)
    {
        _details = initialDetails;
        _loop = RunAsync(beat, period, time, _stop.Token);
    }

    /// <summary>The checkpoint ref the next heartbeat carries.</summary>
    public object? Details
    {
        get => Volatile.Read(ref _details);
        set => Volatile.Write(ref _details, value);
    }

    private async Task RunAsync(Action<object?> beat, TimeSpan period, TimeProvider time, CancellationToken ct)
    {
        beat(Details);
        using var timer = new PeriodicTimer(period, time);
        try
        {
            while (await timer.WaitForNextTickAsync(ct)) beat(Details);
        }
        catch (OperationCanceledException)
        {
            // Stopped with the activity.
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _loop;
        _stop.Dispose();
    }
}
