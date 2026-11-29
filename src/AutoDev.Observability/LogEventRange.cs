namespace AutoDev.Observability;

/// <summary>An inclusive range of log event IDs owned by one group.</summary>
public sealed record LogEventRange(string Group, int First, int Last)
{
    /// <summary>True when <paramref name="eventId"/> is in the range.</summary>
    public bool Contains(int eventId) => eventId >= First && eventId <= Last;
}
