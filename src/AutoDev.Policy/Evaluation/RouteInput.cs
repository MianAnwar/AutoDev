using AutoDev.Contracts.Model;

namespace AutoDev.Policy.Evaluation;

/// <summary>What routing reads from <c>intake.case_brief</c> and <c>intake.safety_flags</c> (spec Section 2.3 row 9).</summary>
/// <param name="Summary">Brief summary, scanned only by keyword heuristics; never logged or traced.</param>
public sealed record RouteInput(
    string Tenant,
    string? Repo,
    string? Component,
    IReadOnlyList<string> Lobs,
    CaseKind Kind,
    bool SecuritySensitive,
    string? Summary,
    bool InjectionFlagged,
    bool Synthetic);
