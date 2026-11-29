using AutoDev.Contracts;
using AutoDev.Edge.Security;
using AutoDev.Governor.GitHub;
using AutoDev.Governor.Rules;
using AutoDev.Observability;

namespace AutoDev.Governor.Service;

/// <summary>Governor logs: repo, PR number, conclusion and error codes only.</summary>
internal static partial class GovernorLog
{
    [LoggerMessage(EventId = EdgeLogEvents.CheckPosted, EventName = "governor.check_posted", Level = LogLevel.Information,
        Message = "Posted autodev/governance {Conclusion} on {Repo}#{Number}")]
    public static partial void CheckPosted(ILogger logger, GovernanceConclusion conclusion, string repo, int number);

    [LoggerMessage(EventId = EdgeLogEvents.CheckFailed, EventName = "governor.check_failed", Level = LogLevel.Error,
        Message = "Evaluating {Repo}#{Number} failed ({ErrorCode})")]
    public static partial void CheckFailed(ILogger logger, string repo, int number, string errorCode);
}

/// <summary>Evaluates queued PRs (spec Section 7.6 SLO: the check is posted within 60 s of the PR event).</summary>
public sealed class GovernorWorker(GovernorQueue queue, GovernorEvaluator evaluator, TimeProvider time, ILogger<GovernorWorker> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (GovernorJob job in queue.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    GovernanceVerdict verdict = await evaluator.EvaluateAsync(job.Repo, job.Number, stoppingToken).ConfigureAwait(false);
                    AutoDevTelemetry.GovernorCheckLatency.Record((time.GetUtcNow() - job.ReceivedAt).TotalSeconds);
                    GovernorLog.CheckPosted(logger, verdict.Conclusion, job.Repo.FullName(), job.Number);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    GovernorLog.CheckFailed(logger, job.Repo.FullName(), job.Number, ErrorCodes.For(e));
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
    }
}

/// <summary>Re-queues every open PR of the governed repos every 10 minutes (spec Section 8.4 reconciler).</summary>
public sealed class GovernorReconciler(GovernorQueue queue, IGovernorGitHub github, GovernorOptions options, TimeProvider time,
    ILogger<GovernorReconciler> logger) : BackgroundService
{
    /// <summary>Queues the open PRs of every configured repo once.</summary>
    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        foreach (string name in options.ConfigRepos.Concat(options.ReconcileRepos).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            RepoId repo = RepoId.Parse(name);
            try
            {
                foreach (int number in await github.ListOpenPullRequestsAsync(repo, cancellationToken).ConfigureAwait(false))
                    queue.Enqueue(new GovernorJob(repo, number, time.GetUtcNow()));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                GovernorLog.CheckFailed(logger, name, 0, ErrorCodes.For(e));
            }
        }
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.ReconcileInterval, time);
        try
        {
            do
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
    }
}
