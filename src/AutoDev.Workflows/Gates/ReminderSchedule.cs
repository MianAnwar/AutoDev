using AutoDev.Contracts.Gates;

namespace AutoDev.Workflows.Gates;

/// <summary>
/// Reminder and expiry arithmetic on business time (spec Sections 4.6 and 8.4). Each rung waits its business-time delta
/// after the previous one on the snapshotted calendar; nothing outlives the hard cap of 7 calendar days.
/// </summary>
public static class ReminderSchedule
{
    /// <summary>The hard expiry: the gate's expiry, at most 7 calendar days after it opened.</summary>
    public static DateTimeOffset HardExpiry(GateSpec spec, DateTimeOffset openedAt) => openedAt + spec.EffectiveExpiry();

    /// <summary>When rung <paramref name="index"/> is due, given when the previous rung was due; capped at the hard expiry.</summary>
    public static DateTimeOffset Due(GateSpec spec, int index, DateTimeOffset previous, DateTimeOffset openedAt)
    {
        DateTimeOffset cap = HardExpiry(spec, openedAt);
        if (index >= spec.Ladder.Count) return cap;
        DateTimeOffset due = spec.Calendar.AddBusinessTime(previous, spec.Ladder[index].Wait);
        return due < cap ? due : cap;
    }

    /// <summary>Every due time of the ladder, for cards and tests.</summary>
    public static IReadOnlyList<DateTimeOffset> All(GateSpec spec, DateTimeOffset openedAt)
    {
        var due = new List<DateTimeOffset>();
        DateTimeOffset previous = openedAt;
        for (int i = 0; i < spec.Ladder.Count; i++)
        {
            previous = Due(spec, i, previous, openedAt);
            due.Add(previous);
        }
        return due;
    }
}
