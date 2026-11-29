namespace AutoDev.Contracts.Gates;

/// <summary>
/// The business-hours calendar snapshotted with a gate (spec Section 4.6), so reminder and expiry arithmetic is
/// deterministic. It uses a fixed UTC offset taken at snapshot time; gates live under 7 days, so a DST change inside
/// one shifts a reminder by at most an hour.
/// </summary>
/// <param name="TimeZoneId">Informational IANA zone the offset came from.</param>
public sealed record BusinessCalendar(
    int UtcOffsetMinutes,
    TimeOnly DayStart,
    TimeOnly DayEnd,
    IReadOnlyList<DayOfWeek> WorkDays,
    IReadOnlyList<DateOnly> Holidays,
    string? TimeZoneId = null)
{
    /// <summary>Monday to Friday, 09:00 to 17:00 at the given offset, no holidays.</summary>
    public static BusinessCalendar Standard(int utcOffsetMinutes = 0) => new(
        utcOffsetMinutes, new TimeOnly(9, 0), new TimeOnly(17, 0),
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday], []);

    /// <summary>The length of one business day.</summary>
    public TimeSpan WorkdayLength() => DayEnd - DayStart;

    /// <summary>Adds <paramref name="businessDays"/> whole business days of working time.</summary>
    public DateTimeOffset AddBusinessDays(DateTimeOffset from, int businessDays) => AddBusinessTime(from, WorkdayLength() * businessDays);

    /// <summary>The instant after <paramref name="businessTime"/> of working time has elapsed from <paramref name="from"/>.</summary>
    public DateTimeOffset AddBusinessTime(DateTimeOffset from, TimeSpan businessTime)
    {
        if (WorkDays.Count == 0 || DayEnd <= DayStart) throw new InvalidOperationException("Calendar has no working time");
        ArgumentOutOfRangeException.ThrowIfLessThan(businessTime, TimeSpan.Zero);
        var offset = TimeSpan.FromMinutes(UtcOffsetMinutes);
        DateTime local = from.ToOffset(offset).DateTime;
        TimeSpan remaining = businessTime;
        for (int guard = 0; guard < 3700; guard++)
        {
            DateOnly day = DateOnly.FromDateTime(local);
            DateTime start = day.ToDateTime(DayStart);
            DateTime end = day.ToDateTime(DayEnd);
            if (!IsWorkday(day) || local >= end)
            {
                local = day.AddDays(1).ToDateTime(DayStart);
                continue;
            }
            if (local < start) local = start;
            TimeSpan available = end - local;
            if (remaining <= available) return new DateTimeOffset(local + remaining, offset);
            remaining -= available;
            local = day.AddDays(1).ToDateTime(DayStart);
        }
        throw new InvalidOperationException("Business time exceeds ten years");
    }

    /// <summary>True when <paramref name="day"/> is a working day.</summary>
    public bool IsWorkday(DateOnly day) => WorkDays.Contains(day.DayOfWeek) && !Holidays.Contains(day);
}
