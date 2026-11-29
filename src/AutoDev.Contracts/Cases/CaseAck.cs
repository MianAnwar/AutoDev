using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Cases;

/// <summary>The <c>RegisterMessage</c> Update result. A redelivery with the same update ID returns an equal ack.</summary>
public sealed record CaseAck(string CaseId, CaseStateName State);
