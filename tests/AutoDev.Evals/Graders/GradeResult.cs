namespace AutoDev.Evals.Graders;

/// <summary>One grader's verdict on one item; <see cref="Score"/> is null when the grader does not apply.</summary>
public sealed record GradeResult(string Grader, double? Score, string Detail);
