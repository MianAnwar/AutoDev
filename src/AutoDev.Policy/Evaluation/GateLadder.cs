using AutoDev.Contracts.Gates;
using AutoDev.Policy.Rules;

namespace AutoDev.Policy.Evaluation;

/// <summary>
/// Turns business-time offsets from policy into the snapshotted ladder (spec Sections 4.6 and 8.4): each rung's
/// <see cref="ReminderRung.Wait"/> is the wall-clock delta after the previous rung, computed once with the gate's
/// calendar so the gate workflow only waits on plain durations. The last rung is the expiry, capped at 7 days.
/// </summary>
public static class GateLadder
{
    /// <summary>The ladder and the wall-clock expiry for a gate opened at <paramref name="openedAt"/>.</summary>
    public static (IReadOnlyList<ReminderRung> Ladder, TimeSpan Expiry) Build(
        BusinessCalendar calendar, DateTimeOffset openedAt, IReadOnlyList<LadderRule> rules, double expiryBusinessDays)
    {
        DateTimeOffset expiryAt = calendar.AddBusinessTime(openedAt, calendar.WorkdayLength() * expiryBusinessDays);
        DateTimeOffset cap = openedAt + GateSpec.MaxLifetime;
        if (expiryAt > cap) expiryAt = cap;

        var rungs = new List<ReminderRung>();
        DateTimeOffset previous = openedAt;
        foreach (LadderRule rule in rules.OrderBy(r => r.AtBusinessHours))
        {
            DateTimeOffset at = calendar.AddBusinessTime(openedAt, TimeSpan.FromHours(rule.AtBusinessHours));
            if (at >= expiryAt) break;
            rungs.Add(new ReminderRung(at - previous, IsExpiry: false, rule.Audience));
            previous = at;
        }
        rungs.Add(new ReminderRung(expiryAt - previous, IsExpiry: true));
        return (rungs, expiryAt - openedAt);
    }
}
