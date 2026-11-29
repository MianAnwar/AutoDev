using AutoDev.Evals.Graders;

namespace AutoDev.Evals.Reporting;

/// <summary>The grades of one bench item.</summary>
public sealed record ItemReport(string Id, string Kind, string DataClass, decimal? CostUsd, IReadOnlyList<GradeResult> Grades);
