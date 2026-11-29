using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;

namespace AutoDev.Data.KillSwitches;

/// <summary>A request to engage a kill switch (spec Section 8.7). The engager is recorded as an actor hash, never a raw ID.</summary>
public sealed record KillSwitchEngagement(PauseLevel Level, KillSwitchScope Scope, string ReasonCode, DateTimeOffset Now, string? CommandId = null, string? EngagedByHash = null);
