using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// The unsigned <c>Nudge</c> signal: a wake-up hint only. The case re-checks breaker, budget and kill-switch state
/// through <c>GetControlState</c> before it acts, so a forged nudge changes nothing.
/// </summary>
public sealed record Nudge(NudgeReason Reason, DateTimeOffset At);
