using Google.Protobuf;
using Google.Protobuf.Reflection;
using Temporalio.Api.Common.V1;
using Temporalio.Api.History.V1;
using Temporalio.Common;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>Walks recorded histories and measures every payload (spec Section 4.2: tests fail any payload over 256 KB).</summary>
public static class HistoryPayloads
{
    /// <summary>Every history of a case: each case run (across continue-as-new) and every workflow that ran an activity.</summary>
    public static async Task<IReadOnlyList<WorkflowHistory>> CollectAsync(CaseHarness h, StartedCase c)
    {
        var histories = new List<WorkflowHistory>();
        string? runId = c.FirstRunId;
        while (runId is not null)
        {
            WorkflowHistory run = await h.Client.GetWorkflowHandle(c.Start.WorkflowId, runId).FetchHistoryAsync();
            histories.Add(run);
            HistoryEvent last = run.Events.Last();
            runId = last.WorkflowExecutionContinuedAsNewEventAttributes?.NewExecutionRunId;
        }
        foreach (string id in h.Scenario.WorkflowIds.Keys.Where(id => id.Length > 0 && id != c.Start.WorkflowId).Order(StringComparer.Ordinal))
            histories.Add(await h.Client.GetWorkflowHandle(id).FetchHistoryAsync());
        return histories;
    }

    /// <summary>The largest payload, in bytes, across every history of the case.</summary>
    public static async Task<int> LargestAsync(CaseHarness h, StartedCase c) =>
        (await CollectAsync(h, c)).SelectMany(history => history.Events).Max(Largest);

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
