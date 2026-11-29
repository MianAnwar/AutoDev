namespace AutoDev.Data.Cases;

/// <summary>The current case of a thread, and whether this call allocated it.</summary>
public sealed record CaseThreadResult(CaseThread Thread, bool Created);
