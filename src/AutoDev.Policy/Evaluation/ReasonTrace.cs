namespace AutoDev.Policy.Evaluation;

/// <summary>An ordered trace of the rules a pure policy function applied; it is stored with every decision artifact.</summary>
public sealed class ReasonTrace
{
    private readonly List<ReasonStep> _steps = [];

    /// <summary>The steps so far.</summary>
    public IReadOnlyList<ReasonStep> Steps => _steps;

    /// <summary>Records one rule application.</summary>
    public ReasonTrace Add(string rule, string outcome)
    {
        _steps.Add(new ReasonStep(rule, outcome));
        return this;
    }
}
