using AutoDev.Data.Inbox;
using AutoDev.Observability;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Temporalio.Exceptions;

namespace AutoDev.Dispatcher.Relay;

/// <summary>
/// The InboxRelay (spec Sections 3.1, D13, 10.1 and 10.5): claims pending rows (<c>FOR UPDATE SKIP LOCKED</c> in Postgres),
/// relays up to 16 at a time, and marks each dispatched, leaves it pending (deferred), or records a failure. A failed row
/// gets a not-before time in the store, so no replica claims it again before <see cref="DispatcherOptions.LeaseFor"/>; the
/// 10th failure parks it and alerts. When Temporal or the directory is unavailable the relay backs off as a whole (jittered
/// exponential) without spending the rows' attempts. It also purges expired actor tokens every
/// <see cref="DispatcherOptions.ActorTokenPurgeInterval"/> and expired rows every <see cref="DispatcherOptions.PurgeInterval"/>.
/// </summary>
public sealed class InboxRelayService(IInboxStore inbox, InboxDispatcher dispatcher, DispatcherOptions options, TimeProvider time,
    ILogger<InboxRelayService> logger) : BackgroundService
{
    private DateTimeOffset _nextPurge = DateTimeOffset.MinValue;
    private DateTimeOffset _nextTokenPurge = DateTimeOffset.MinValue;

    /// <summary>Purges when due, then claims and relays one batch. Returns the rows handled, or -1 when a dependency was down.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        if (now >= _nextTokenPurge)
        {
            // The token TTL job (spec Section 4.6: tokens live at most 5 minutes), before the claim so no expired token is relayed.
            await inbox.PurgeExpiredActorTokensAsync(now, cancellationToken).ConfigureAwait(false);
            _nextTokenPurge = now + options.ActorTokenPurgeInterval;
        }
        if (now >= _nextPurge)
        {
            await inbox.PurgeExpiredAsync(now, cancellationToken).ConfigureAwait(false);
            _nextPurge = now + options.PurgeInterval;
        }

        IReadOnlyList<InboxEntry> batch = await inbox.ClaimPendingAsync(options.BatchSize, options.LeaseFor, now, cancellationToken).ConfigureAwait(false);
        int dependencyDown = 0;
        await Parallel.ForEachAsync(batch, new ParallelOptions { MaxDegreeOfParallelism = options.Concurrency, CancellationToken = cancellationToken },
            async (entry, ct) =>
            {
                if (!await RelayAsync(entry, ct).ConfigureAwait(false)) Interlocked.Exchange(ref dependencyDown, 1);
            }).ConfigureAwait(false);
        return dependencyDown == 1 ? -1 : batch.Count;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var backoff = new RelayBackoff(options.IdleDelayMin, options.IdleDelayMax);
        while (!stoppingToken.IsCancellationRequested)
        {
            int handled;
            try
            {
                handled = await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                DispatcherLog.Backoff(logger, "inbox_unavailable", ErrorCodes.For(e));
                handled = -1;
            }
            if (handled > 0)
            {
                backoff.Reset();
                continue;
            }
            if (handled < 0) DispatcherLog.Backoff(logger, "dependency_down", "unavailable");
            await Task.Delay(handled < 0 ? backoff.NextAfterFailure() : backoff.NextIdle(), time, stoppingToken).ConfigureAwait(false);
        }
    }

    /// <summary>Relays one row; false when a dependency is down (the row stays leased and is retried later).</summary>
    private async Task<bool> RelayAsync(InboxEntry entry, CancellationToken cancellationToken)
    {
        string key = entry.Row.Key;
        DateTimeOffset now = time.GetUtcNow();
        string source = entry.Row.Source;
        DispatchOutcome outcome;
        try
        {
            outcome = await dispatcher.DispatchAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (IsDependencyDown(e) && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception e) when (!cancellationToken.IsCancellationRequested)
        {
            string code = ErrorCodes.For(e);
            InboxStatus status = await inbox.RecordFailureAsync(key, code, now, now + options.LeaseFor, cancellationToken).ConfigureAwait(false);
            DispatcherLog.Failed(logger, source, code, entry.Attempts + 1);
            DispatcherLog.RelayedRows.Add(1, new(MetricLabels.Channel, source), new(MetricLabels.Outcome, "failed"));
            if (status == InboxStatus.Parked)
            {
                DispatcherLog.ParkedRow(logger, source, code);
                DispatcherLog.Parked.Add(1, new KeyValuePair<string, object?>(MetricLabels.Channel, source));
            }
            return true;
        }

        DispatcherLog.RelayedRows.Add(1, new(MetricLabels.Channel, source), new(MetricLabels.Outcome, outcome.Status.ToString()));
        switch (outcome.Status)
        {
            case DispatchStatus.Dispatched:
                await inbox.MarkDispatchedAsync(key, outcome.CaseId!, now, cancellationToken).ConfigureAwait(false);
                DispatcherLog.Lag.Record((now - entry.Row.ReceivedAt).TotalSeconds, new KeyValuePair<string, object?>(MetricLabels.Channel, source));
                DispatcherLog.Relayed(logger, source, outcome.Code);
                break;
            case DispatchStatus.Dropped:
                await inbox.MarkDispatchedAsync(key, outcome.CaseId ?? InboxDispatcher.NoCase, now, cancellationToken).ConfigureAwait(false);
                DispatcherLog.Dropped(logger, source, outcome.Code);
                break;
            case DispatchStatus.Deferred:
                DispatcherLog.Dropped(logger, source, outcome.Code);
                break;
        }
        return true;
    }

    /// <summary>Faults that say a dependency is unavailable rather than that the row is bad.</summary>
    public static bool IsDependencyDown(Exception e) => e switch
    {
        RpcException rpc => rpc.Code is RpcException.StatusCode.Unavailable or RpcException.StatusCode.DeadlineExceeded
            or RpcException.StatusCode.ResourceExhausted or RpcException.StatusCode.Aborted,
        RpcTimeoutOrCanceledException => true,
        HttpRequestException => true,
        _ => false,
    };
}
