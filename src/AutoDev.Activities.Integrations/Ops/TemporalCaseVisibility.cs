using System.Globalization;
using System.Runtime.CompilerServices;
using AutoDev.Contracts;
using AutoDev.Contracts.Model;
using Temporalio.Client;

namespace AutoDev.Activities.Integrations.Ops;

/// <summary><see cref="ICaseVisibility"/> over a Temporal visibility query on the <see cref="AutoDevSearchAttributes"/>.</summary>
public sealed class TemporalCaseVisibility(ITemporalClient client) : ICaseVisibility
{
    /// <inheritdoc />
    public async IAsyncEnumerable<OpenCase> ListCandidatesAsync(DateTimeOffset enteredBefore, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string before = enteredBefore.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        string query = $"WorkflowType = '{WorkflowTypes.Case}' AND ExecutionStatus = 'Running' AND " +
            $"({AutoDevSearchAttributes.NotificationDebt.Name} = true OR {AutoDevSearchAttributes.StateEnteredAt.Name} < '{before}')";
        await foreach (WorkflowExecution execution in client.ListWorkflowsAsync(query, new WorkflowListOptions { Rpc = new RpcOptions { CancellationToken = cancellationToken } }))
        {
            var attributes = execution.TypedSearchAttributes;
            if (!attributes.TryGetValue(AutoDevSearchAttributes.State, out string? state) || !Enum.TryParse(state, out CaseStateName parsed)) continue;
            attributes.TryGetValue(AutoDevSearchAttributes.StateEnteredAt, out DateTimeOffset entered);
            attributes.TryGetValue(AutoDevSearchAttributes.NotificationDebt, out bool debt);
            string caseId = attributes.TryGetValue(AutoDevSearchAttributes.CaseId, out string? id) && id is not null ? id
                : WorkflowIds.TryParseCaseId(execution.Id, out string? parsedId) ? parsedId : execution.Id;
            yield return new OpenCase(execution.Id, caseId, parsed, entered, debt);
        }
    }
}
