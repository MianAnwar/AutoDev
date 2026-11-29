using AutoDev.Contracts.Gates;

namespace AutoDev.Policy.Rules;

/// <summary>A business calendar as policy writes it; snapshotted into the gate as <see cref="BusinessCalendar"/>.</summary>
public sealed class CalendarRule
{
    public int UtcOffsetMinutes { get; set; }

    public string? TimeZoneId { get; set; }

    public string DayStart { get; set; } = "09:00";

    public string DayEnd { get; set; } = "17:00";

    public List<DayOfWeek> WorkDays { get; set; } = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    public List<DateOnly> Holidays { get; set; } = [];

    /// <summary>The snapshot form.</summary>
    public BusinessCalendar ToCalendar() =>
        new(UtcOffsetMinutes, TimeOnly.Parse(DayStart, System.Globalization.CultureInfo.InvariantCulture),
            TimeOnly.Parse(DayEnd, System.Globalization.CultureInfo.InvariantCulture), WorkDays.ToList(), Holidays.ToList(), TimeZoneId);
}
