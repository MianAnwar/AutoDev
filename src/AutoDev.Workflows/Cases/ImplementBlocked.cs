using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Cases;

/// <summary>
/// The re-check before implementing failed (spec Section 4.6): a kill switch is engaged (<paramref name="Level"/> set),
/// or the approval lapsed (7 days Low and Medium, 3 days High) and needs a fresh decision.
/// </summary>
public sealed record ImplementBlocked(string ReasonCode, PauseLevel? Level = null, string? CommandId = null);
