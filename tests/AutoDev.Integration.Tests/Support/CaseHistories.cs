using AutoDev.Contracts;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using Temporalio.Api.Common.V1;
using Temporalio.Api.History.V1;
using Temporalio.Client;
using Temporalio.Common;

namespace AutoDev.Integration.Tests.Support;

/// <summary>Walks the histories of a case and measures every payload (spec Section 4.2: tests fail any payload over 256 KB).</summary>
internal static class CaseHistories
{
    /// <summary>
    /// Every run of the case (across continue-as-new), every child it started (phases and gates, recursively) and the repo
    /// coordinator, which an activity starts with signal-with-start.
    /// </summary>
    public static async Task<IReadOnlyList<WorkflowHistory>> CollectAsync(ITemporalClient client, string caseId, RepoId repo)
    {
        var histories = new List<WorkflowHistory>();
        var pending = new Queue<string>([WorkflowIds.Case(caseId), WorkflowIds.RepoCoordinator(repo)]);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (pending.TryDequeue(out string? id))
        {
            if (!seen.Add(id)) continue;
            string? runId = (await client.GetWorkflowHandle(id).DescribeAsync()).RunId;
            foreach (WorkflowHistory run in await RunsAsync(client, id, runId))
            {
                histories.Add(run);
                foreach (HistoryEvent e in run.Events)
                {
                    if (e.StartChildWorkflowExecutionInitiatedEventAttributes is { } child) pending.Enqueue(child.WorkflowId);
                }
            }
        }
        return histories;
    }

    /// <summary>The largest payload, in bytes, across <paramref name="histories"/>.</summary>
    public static int Largest(IEnumerable<WorkflowHistory> histories) => histories.SelectMany(h => h.Events).Max(Largest);

    // Every run of a workflow ID: the latest run's history names its first execution's run ID, and each run names the next.
    private static async Task<IReadOnlyList<WorkflowHistory>> RunsAsync(ITemporalClient client, string id, string? latestRunId)
    {
        WorkflowHistory latest = await client.GetWorkflowHandle(id, latestRunId).FetchHistoryAsync();
        string? first = latest.Events.First().WorkflowExecutionStartedEventAttributes?.FirstExecutionRunId;
        if (string.IsNullOrEmpty(first) || first == latestRunId) return [latest];
        var runs = new List<WorkflowHistory>();
        for (string? runId = first; runId is not null;)
        {
            WorkflowHistory run = await client.GetWorkflowHandle(id, runId).FetchHistoryAsync();
            runs.Add(run);
            runId = run.Events.Last().WorkflowExecutionContinuedAsNewEventAttributes?.NewExecutionRunId;
        }
        return runs;
    }

    private static int Largest(IMessage message)
    {
        if (message is Payload payload) return payload.CalculateSize();
        int largest = 0;
        foreach (FieldDescriptor field in message.Descriptor.Fields.InDeclarationOrder())
        {
            if (field.FieldType != FieldType.Message) continue;
            object? value = field.Accessor.GetValue(message);
            IEnumerable<IMessage> children = value switch
            {
                IMessage single => [single],
                System.Collections.IDictionary map => map.Values.OfType<IMessage>(),
                System.Collections.IEnumerable list => list.OfType<IMessage>(),
                _ => [],
            };
            foreach (IMessage child in children) largest = Math.Max(largest, Largest(child));
        }
        return largest;
    }
}
