using AutoDev.Evals.Bench;

namespace AutoDev.Evals.Graders;

/// <summary>A deterministic grader (spec Section 11.6: deterministic graders run first).</summary>
public interface IGrader
{
    /// <summary>The metric name used in the report.</summary>
    string Name { get; }

    /// <summary>Grades one item.</summary>
    GradeResult Grade(BenchItem item);
}
