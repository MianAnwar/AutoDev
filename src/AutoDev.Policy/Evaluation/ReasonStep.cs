namespace AutoDev.Policy.Evaluation;

/// <summary>One rule the evaluator applied and what it concluded (spec Section 8.4: every decision is explainable).</summary>
/// <param name="Rule">A stable rule ID such as <c>risk.size.medium</c>; never user text.</param>
/// <param name="Outcome">What the rule decided, as metadata (paths, tiers, counts).</param>
public sealed record ReasonStep(string Rule, string Outcome);
