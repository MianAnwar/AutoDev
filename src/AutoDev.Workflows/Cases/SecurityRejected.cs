namespace AutoDev.Workflows.Cases;

/// <summary>The message that started the case failed verification once trusted keys loaded; the case closes silently.</summary>
public sealed record SecurityRejected(string ReasonCode);
