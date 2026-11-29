using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Gates;

/// <summary>
/// One rung of the reminder ladder snapshotted into <see cref="GateSpec.Ladder"/> (spec Section 8.4). The gate waits
/// <see cref="Wait"/> after the previous rung (a delta, not an offset from open); the last rung is the expiry.
/// </summary>
/// <param name="MissingRole">For multi-role quorums, the role reminded separately.</param>
public sealed record ReminderRung(TimeSpan Wait, bool IsExpiry, ReminderAudience Audience = ReminderAudience.Thread, ActorRole? MissingRole = null);
