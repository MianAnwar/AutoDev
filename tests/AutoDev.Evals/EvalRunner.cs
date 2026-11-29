using AutoDev.Evals.Bench;
using AutoDev.Evals.Graders;
using AutoDev.Evals.Reporting;
using AutoDev.Policy;

namespace AutoDev.Evals;

/// <summary>
/// Runs the deterministic graders over every bench item, then (only when explicitly enabled) the LLM judge, and
/// computes the release gates (spec Section 11.6).
/// </summary>
public sealed class EvalRunner(PolicyBundle policy, TimeProvider time)
{
    /// <summary>Environment variable that must also be set before the LLM judge may run.</summary>
    public const string JudgeEnvironmentSwitch = "AUTODEV_EVALS_ALLOW_LLM_JUDGE";

    /// <summary>Grades <paramref name="items"/>.</summary>
    public EvalReport Run(string benchDirectory, IReadOnlyList<BenchItem> items, bool llmJudge)
    {
        if (llmJudge && Environment.GetEnvironmentVariable(JudgeEnvironmentSwitch) != "1")
            throw new InvalidOperationException($"The LLM judge needs --llm-judge and {JudgeEnvironmentSwitch}=1");
        if (llmJudge)
            throw new NotImplementedException("TODO(spec §11.6): Opus judge at high effort, trusted only at kappa >= 0.6 against two human raters on 50 items; run on Message Batches in the eval organization");

        IGrader[] graders = [new FaultLocalizationGrader(), new InventedCitationGrader(), new HiddenTestGrader(), new ChangesetPolicyGrader(policy)];
        var reports = items.Select(item => new ItemReport(item.Id, item.Kind, item.DataClass, item.Candidate?.CostUsd,
            graders.Select(g => g.Grade(item)).ToList())).ToList();
        return new EvalReport(time.GetUtcNow(), benchDirectory, policy.Version, llmJudge, reports, ReleaseGates.Evaluate(reports));
    }
}
