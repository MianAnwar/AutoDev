using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// One schema-bound model call per step (spec Sections 5.2 and 11.4); step IDs in <see cref="LlmStepIds"/>. Spend-limit
/// 429 throws non-retryable <c>SpendLimit</c>; an ordinary 429 throws retryable <c>RateLimited</c> with the next retry delay.
/// </summary>
[ActivityInterface(TaskQueues.Llm, ImplementingGroups.Model)]
public interface ILlmStepActivities
{
    /// <summary>Runs one step; a retry after success returns the stored artifact and spends no tokens.</summary>
    [Activity(ActivityNames.RunLlmStep)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.LlmStep), "{caseId}:{phase}:a{attempt}:{step}:{inputSha256} maps to the stored artifact")]
    Task<LlmStepResult> RunLlmStepAsync(LlmStepInput input);
}
