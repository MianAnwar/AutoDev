namespace AutoDev.Dispatcher.Relay;

/// <summary>Jittered exponential poll delays between <c>min</c> and <c>max</c>, reset when work is found.</summary>
public sealed class RelayBackoff(TimeSpan min, TimeSpan max)
{
    private int _idle;
    private int _failures;

    /// <summary>Work was found: poll again at once next time.</summary>
    public void Reset()
    {
        _idle = 0;
        _failures = 0;
    }

    /// <summary>The delay after an empty poll.</summary>
    public TimeSpan NextIdle() => Delay(_idle++);

    /// <summary>The delay after a dependency failure (grows faster: starts four steps up).</summary>
    public TimeSpan NextAfterFailure() => Delay(4 + _failures++);

    private TimeSpan Delay(int step)
    {
        double ceiling = Math.Min(max.TotalMilliseconds, min.TotalMilliseconds * Math.Pow(2, Math.Min(step, 20)));
        double jittered = ceiling * (0.5 + Random.Shared.NextDouble() / 2);
        return TimeSpan.FromMilliseconds(Math.Max(min.TotalMilliseconds, jittered));
    }
}
