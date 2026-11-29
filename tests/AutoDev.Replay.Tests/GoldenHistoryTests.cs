using System.Runtime.CompilerServices;
using AutoDev.Workflows;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Common;
using Temporalio.Worker;

namespace AutoDev.Replay.Tests;

/// <summary>
/// Replays the committed golden histories against the current workflow code (spec Section 11.6): any
/// non-determinism fails the build, which is how an orchestrator change proves it is replay-safe.
/// </summary>
/// <remarks>
/// Regenerate the golden files after an intended, versioned change: run this project with
/// <c>AUTODEV_REGENERATE_HISTORIES=1</c> (for example
/// <c>AUTODEV_REGENERATE_HISTORIES=1 dotnet test --project tests/AutoDev.Replay.Tests</c>). The capture runs
/// <see cref="GoldenScenarios"/> on the time-skipping server and rewrites <c>Histories/*.json</c> in the source tree;
/// commit them with the change. Without the variable the test only replays.
/// </remarks>
public sealed class GoldenHistoryTests
{
    private const string RegenerateVariable = "AUTODEV_REGENERATE_HISTORIES";

    [Fact]
    public async Task Golden_histories_replay_without_nondeterminism()
    {
        string directory = Environment.GetEnvironmentVariable(RegenerateVariable) == "1"
            ? await RegenerateAsync()
            : Path.Combine(AppContext.BaseDirectory, "Histories");
        IReadOnlyList<WorkflowHistory> histories = Load(directory);
        Assert.True(histories.Count(h => h.Id.Count(c => c == '/') == 1) >= 4, "Expected the case histories of S1 and three other paths");

        var options = new WorkflowReplayerOptions();
        foreach (Type workflow in WorkflowSets.All) options.AddWorkflow(workflow);
        var replayer = new WorkflowReplayer(options);
        var failures = new List<string>();
        foreach (WorkflowReplayResult result in await replayer.ReplayWorkflowsAsync(histories, throwOnReplayFailure: false, TestContext.Current.CancellationToken))
        {
            if (result.ReplayFailure is not null) failures.Add($"{result.History.Id}: {result.ReplayFailure.GetType().Name} {result.ReplayFailure.Message}");
        }
        Assert.Empty(failures);
    }

    /// <summary>File names encode the workflow ID (<c>/</c> becomes <c>~</c>) and the run index.</summary>
    private static IReadOnlyList<WorkflowHistory> Load(string directory) =>
        [.. Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal).Select(file =>
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string workflowId = name[(name.IndexOf("--", StringComparison.Ordinal) + 2)..name.LastIndexOf("--", StringComparison.Ordinal)].Replace('~', '/');
            return WorkflowHistory.FromJson(workflowId, File.ReadAllText(file));
        })];

    /// <summary>Re-captures every golden history into the source tree and returns that directory.</summary>
    private static async Task<string> RegenerateAsync([CallerFilePath] string source = "")
    {
        string directory = Path.Combine(Path.GetDirectoryName(source)!, "Histories");
        foreach (string old in Directory.GetFiles(directory, "*.json")) File.Delete(old);
        foreach ((string name, Func<Scenario> setup, Func<CaseHarness, Task<StartedCase>> run) in GoldenScenarios.All)
        {
            await using CaseHarness h = await CaseHarness.StartAsync(setup());
            StartedCase c = await run(h);
            var runs = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (WorkflowHistory history in await HistoryPayloads.CollectAsync(h, c))
            {
                int index = runs[history.Id] = runs.GetValueOrDefault(history.Id) + 1;
                string file = $"{name}--{history.Id.Replace('/', '~')}--{index}.json";
                await File.WriteAllTextAsync(Path.Combine(directory, file), history.ToJson(), TestContext.Current.CancellationToken);
            }
        }
        return directory;
    }
}
