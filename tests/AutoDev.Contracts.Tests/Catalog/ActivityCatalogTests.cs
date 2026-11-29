using System.Reflection;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using Temporalio.Activities;
using Temporalio.Workflows;

namespace AutoDev.Contracts.Tests.Catalog;

/// <summary>The activity contracts are complete and consistent with the options catalog and spec Section 10.6.</summary>
public sealed class ActivityCatalogTests
{
    [Fact]
    public void Activity_names_are_unique_and_every_constant_is_declared_by_an_interface()
    {
        var declared = ActivityCatalog.All.Select(a => a.Name).ToList();
        Assert.Equal(declared.Count, declared.Distinct().Count());
        var constants = typeof(ActivityNames).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetValue(null)!).ToList();
        Assert.Equal(constants.Order(), declared.Order());
    }

    [Fact]
    public void Every_activity_takes_one_record_and_names_an_existing_options_on_its_queue()
    {
        foreach (ActivityDescriptor activity in ActivityCatalog.All)
        {
            Assert.True(activity.InputType.IsClass, $"{activity.Name} input must be a record");
            ActivityOptions options = ActivityCatalog.OptionsFor(activity.Name);
            Assert.True(options.TaskQueue == activity.TaskQueue, $"{activity.Name}: options {activity.OptionsName} run on {options.TaskQueue}, interface on {activity.TaskQueue}");
            Assert.False(string.IsNullOrWhiteSpace(activity.Idempotency), activity.Name);
        }
    }

    [Fact]
    public void Every_interface_registers_on_a_worker_by_interface_type()
    {
        foreach (Type iface in ActivityCatalog.Interfaces)
        {
            object proxy = DispatchProxy.Create(iface, typeof(ThrowingProxy));
            var definitions = ActivityDefinition.CreateAll(iface, proxy);
            Assert.Equal(ActivityCatalog.All.Where(a => a.Interface == iface).Select(a => a.Name).Order(), definitions.Select(d => d.Name!).Order());
        }
    }

    [Fact]
    public void Every_option_bounds_its_retries_and_keeps_start_to_close_within_schedule_to_close()
    {
        foreach (string name in ActivityOptionsCatalog.Names)
        {
            ActivityOptions o = ActivityOptionsCatalog.For(name);
            Assert.True(o.RetryPolicy!.MaximumAttempts > 0 || o.ScheduleToCloseTimeout is not null, name);
            Assert.True(o.StartToCloseTimeout <= o.ScheduleToCloseTimeout, name);
            Assert.True(TaskQueues.All.Contains(o.TaskQueue), name);
            Assert.NotSame(o, ActivityOptionsCatalog.For(name));
        }
    }

    [Fact]
    public void Options_match_spec_section_10_6()
    {
        AssertOptions(ActivityOptionsCatalog.Chat, TaskQueues.Integrations, 30, 3600, 2, 60, 20,
            ErrorTypes.ChatAuth, ErrorTypes.ChannelNotFound, ErrorTypes.ChannelArchived, ErrorTypes.NotInChannel, ErrorTypes.MessageNotFound, ErrorTypes.DlpBlocked);
        Assert.Equal(CancellationToken.None, ActivityOptionsCatalog.ChatDetached.CancellationToken);
        Assert.Null(ActivityOptionsCatalog.Chat.CancellationToken);
        AssertOptions(ActivityOptionsCatalog.GateCard, TaskQueues.Integrations, 30, 86400, 5, 300, 0, ErrorTypes.ChatAuth);
        AssertOptions(ActivityOptionsCatalog.Jira, TaskQueues.Integrations, 60, 21600, 5, 300, 10, ErrorTypes.JiraBadRequest, ErrorTypes.JiraAuth, ErrorTypes.JiraNotFound);
        AssertOptions(ActivityOptionsCatalog.GitHub, TaskQueues.GitHubWrite, 60, 7200, 5, 300, 8, ErrorTypes.GitHubAuth, ErrorTypes.GitHubNotFound, ErrorTypes.GitHubUnprocessable);
        AssertOptions(ActivityOptionsCatalog.GitHubPublish, TaskQueues.GitHubWrite, 60, 7200, 5, 300, 8,
            ErrorTypes.GitHubAuth, ErrorTypes.GitHubNotFound, ErrorTypes.GitHubUnprocessable, ErrorTypes.HeadMismatch);
        AssertOptions(ActivityOptionsCatalog.Integrations, TaskQueues.Integrations, 60, 1800, 2, 60, 10);
        AssertOptions(ActivityOptionsCatalog.LeaseRequest, TaskQueues.Integrations, 30, 600, 1, 30, 10);
        AssertOptions(ActivityOptionsCatalog.Redaction, TaskQueues.Integrations, 120, 900, 2, 30, 6);
        AssertOptions(ActivityOptionsCatalog.ArtifactIo, TaskQueues.Integrations, 30, 600, 1, 30, 10, ErrorTypes.HashMismatch);
        AssertOptions(ActivityOptionsCatalog.Sandbox, TaskQueues.Sandbox, 60, 1800, 2, 60, 10);
        AssertOptions(ActivityOptionsCatalog.SandboxAcquire, TaskQueues.Sandbox, 600, 1800, 10, 120, 5, ErrorTypes.ImageNotAllowlisted);
        Assert.Equal(TimeSpan.FromSeconds(30), ActivityOptionsCatalog.SandboxAcquire.HeartbeatTimeout);
        AssertOptions(ActivityOptionsCatalog.VerificationRun, TaskQueues.Verify, 3600, 7200, 30, 300, 2);
        Assert.Equal(TimeSpan.FromMinutes(1), ActivityOptionsCatalog.VerificationRun.HeartbeatTimeout);

        ActivityOptions llm = ActivityOptionsCatalog.LlmStep;
        AssertOptions(llm, TaskQueues.Llm, 600, 2700, 10, 300, 6,
            ErrorTypes.Refused, ErrorTypes.BadRequest, ErrorTypes.SchemaInvalid, ErrorTypes.SpendLimit, ErrorTypes.BudgetExceeded, ErrorTypes.BudgetPaused,
            ErrorTypes.KillSwitchEngaged, ErrorTypes.AnthropicUnauthorized, ErrorTypes.AnthropicForbidden, ErrorTypes.AnthropicNotFound,
            ErrorTypes.AnthropicContentTooLarge, ErrorTypes.AnthropicUnprocessableEntity);
        Assert.DoesNotContain(ErrorTypes.RateLimited, llm.RetryPolicy!.NonRetryableErrorTypes!);

        AssertOptions(ActivityOptionsCatalog.ImplementerAgent, TaskQueues.AgentsImplement, 55 * 60, 7200, 30, 300, 3,
            ErrorTypes.PolicyViolation, ErrorTypes.KillSwitchEngaged, ErrorTypes.SpendLimit, ErrorTypes.BudgetPaused);
        foreach (ActivityOptions explore in new[] { ActivityOptionsCatalog.InvestigatorAgent, ActivityOptionsCatalog.ImpactAnalystAgent, ActivityOptionsCatalog.ReproducerAgent })
        {
            AssertOptions(explore, TaskQueues.AgentsExplore, 35 * 60, 7200, 30, 300, 3,
                ErrorTypes.PolicyViolation, ErrorTypes.KillSwitchEngaged, ErrorTypes.SpendLimit, ErrorTypes.BudgetPaused);
            Assert.Equal(TimeSpan.FromMinutes(3), explore.HeartbeatTimeout);
        }
    }

    [Fact]
    public void Deadline_and_fairness_helpers_copy_instead_of_mutating()
    {
        ActivityOptions original = ActivityOptionsCatalog.LlmStep;
        ActivityOptions narrowed = original.WithinDeadline(TimeSpan.FromMinutes(4)).WithFairness("ssi-core", "ALPHA");
        Assert.Equal(TimeSpan.FromMinutes(4), narrowed.ScheduleToCloseTimeout);
        Assert.Equal(TimeSpan.FromMinutes(4), narrowed.StartToCloseTimeout);
        Assert.Equal("ssi-core/ALPHA", narrowed.Priority!.FairnessKey);
        Assert.Equal(TimeSpan.FromMinutes(45), original.ScheduleToCloseTimeout);
        Assert.Throws<ArgumentOutOfRangeException>(() => original.WithinDeadline(TimeSpan.Zero));
    }

    [Fact]
    public void Agent_and_step_catalogs_match_sections_5_2_and_5_5()
    {
        Assert.Equal(TimeSpan.FromMinutes(45), AgentCatalog.Get(AgentKind.Implementer).Budget.WallClock);
        Assert.Equal(Effort.XHigh, AgentCatalog.Get(AgentKind.Implementer).EffortForAttempt(3));
        Assert.Equal(Effort.XHigh, AgentCatalog.Get(AgentKind.Implementer).EffortForAttempt(5));
        Assert.Equal(40, AgentCatalog.Get(AgentKind.Investigator).Budget.ToolCalls);
        Assert.Equal(TaskQueues.AgentsExplore, TaskQueues.ForAgent(AgentKind.Reproducer));
        Assert.Equal(10, LlmStepCatalog.All.Count);
        Assert.Equal([LlmStepIds.DiagnosisSynthesizer, LlmStepIds.SolutionPlanner], LlmStepCatalog.All.Where(s => s.Streams()).Select(s => s.Id).Order());
        foreach (LlmStepDefinition step in LlmStepCatalog.All)
        {
            Assert.True(step.MaxInputTokens() > 0, step.Id);
            Assert.True(Pricing.ReservationUsd(step.MaxInputTokens(), step.MaxTokens) <= step.UsdCeiling, step.Id);
        }
        Assert.Equal(1.2211m, Math.Round(Pricing.OpusUsd(32100, 61500, 0, 1186000, 27400), 4));
    }

    private static void AssertOptions(ActivityOptions o, string queue, int startToCloseSeconds, int scheduleToCloseSeconds, int initialSeconds,
        int maxIntervalSeconds, int maxAttempts, params string[] nonRetryable)
    {
        Assert.Equal(queue, o.TaskQueue);
        Assert.Equal(TimeSpan.FromSeconds(startToCloseSeconds), o.StartToCloseTimeout);
        Assert.Equal(TimeSpan.FromSeconds(scheduleToCloseSeconds), o.ScheduleToCloseTimeout);
        Assert.Equal(TimeSpan.FromSeconds(initialSeconds), o.RetryPolicy!.InitialInterval);
        Assert.Equal(2f, o.RetryPolicy.BackoffCoefficient);
        Assert.Equal(TimeSpan.FromSeconds(maxIntervalSeconds), o.RetryPolicy.MaximumInterval);
        Assert.Equal(maxAttempts, o.RetryPolicy.MaximumAttempts);
        Assert.Equal(nonRetryable.Order(), (o.RetryPolicy.NonRetryableErrorTypes ?? []).Order());
    }

    /// <summary>A proxy that stands in for an implementation; activity definitions only need an instance.</summary>
    public class ThrowingProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException();
    }
}
