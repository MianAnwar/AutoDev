using AutoDev.Contracts.Gates;

namespace AutoDev.Policy.Rules;

/// <summary>A reminder at a business-time offset from gate open, for example 4 business hours: thread ping.</summary>
public sealed class LadderRule
{
    public double AtBusinessHours { get; set; }

    public ReminderAudience Audience { get; set; }
}
