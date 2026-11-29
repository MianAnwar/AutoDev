using AutoDev.Workflows.Tests.Support;
using Temporalio.Activities;

namespace AutoDev.Workflows.Tests.PhaseRuns;

/// <summary>Test answers for activities by name; a null answer falls back to the <see cref="FakeActivities"/> one.</summary>
public sealed class PhaseAnswers
{
    private readonly Dictionary<string, Func<object, Task?>> _answers = new(StringComparer.Ordinal);

    /// <summary>Answers activity <paramref name="name"/> (an <c>ActivityNames</c> constant) with <paramref name="answer"/> when it returns a task.</summary>
    public PhaseAnswers On<TIn, TOut>(string name, Func<TIn, Task<TOut>?> answer)
    {
        _answers[name] = input => answer((TIn)input);
        return this;
    }

    /// <summary>The fake's definition, answered first by this set; answered calls are recorded as the fake records them.</summary>
    internal ActivityDefinition Wrap(ActivityDefinition fake, Scenario scenario)
    {
        if (!_answers.TryGetValue(fake.Name!, out Func<object, Task?>? answer)) return fake;
        string recordedAs = fake.MethodInfo!.Name;
        return ActivityDefinition.Create(fake.Name, fake.ReturnType, fake.ParameterTypes, fake.RequiredParameterCount, args =>
        {
            if (answer(args[0]!) is not { } answered) return fake.InvokeAsync(args);
            scenario.Calls.Enqueue((recordedAs, ActivityExecutionContext.Current.Info.WorkflowId ?? "", args[0]));
            return answered;
        });
    }
}
