namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>AdjustBudget</c> Update (spec Sections 4.4 and 10.10). It applies only a signed BudgetExtension
/// <c>gate.decision</c>: the decision tokens must verify for that gate. Up to 2 times the tier cap the case owner
/// suffices; above that the EM must approve.
/// </summary>
/// <param name="GateId">The BudgetExtension gate that decided.</param>
/// <param name="DecisionTokens">The <c>VerifiedActor</c> tokens of the approving decisions.</param>
/// <param name="DecisionRef">The <c>gate.decision</c> artifact.</param>
public sealed record AdjustBudgetRequest(string GateId, decimal NewCapUsd, IReadOnlyList<string> DecisionTokens, ArtifactRef DecisionRef);
