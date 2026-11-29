using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Gates;

/// <summary>The <c>HumanGateWorkflow</c> result: <c>GateResult{status, decisions[]}</c> (spec Section 4.2).</summary>
/// <param name="Cards">Every delivered card copy (<c>gate.cards[]</c>).</param>
public sealed record GateResult(GateStatus Status, IReadOnlyList<GateDecision> Decisions, IReadOnlyList<CardCopy>? Cards = null)
{
    /// <summary>The last non-answer decision, which decided the gate; null when it expired or was withdrawn.</summary>
    public GateDecision? Decisive() => Decisions.LastOrDefault(d => d.Decision != DecisionKind.Answer);
}
