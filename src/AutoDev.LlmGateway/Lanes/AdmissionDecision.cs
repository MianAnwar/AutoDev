namespace AutoDev.LlmGateway.Lanes;

/// <summary>Admit, or reject with a <c>retry-after</c> and a reason (<c>bucket</c>, <c>utilization</c>, <c>fair_share</c>, <c>kill_switch</c>).</summary>
public sealed record AdmissionDecision(bool Admitted, TimeSpan RetryAfter, string Reason, TimeSpan Waited);
