using AutoDev.Data.Inbox;
using AutoDev.Observability;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AutoDev.Dispatcher.Relay;

/// <summary>Where outbox facts go (spec Section 3.1: "outbox for analytics").</summary>
public interface IOutboxPublisher
{
    /// <summary>Publishes a batch; throws to leave it unpublished for the next round.</summary>
    Task PublishAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken = default);
}

/// <summary>
/// Local mode only: logs the count and drops the facts, so the outbox drains during local runs.
/// TODO(spec §3.1): the analytics sink is not named in the spec; Production registers no publisher and no relay until it is.
/// </summary>
public sealed class LocalOutboxPublisher : IOutboxPublisher
{
    /// <inheritdoc />
    public Task PublishAsync(IReadOnlyList<OutboxMessage> messages, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>Relays outbox rows in order, at least once, marking them published after the publisher accepts them.</summary>
public sealed class OutboxRelayService(IOutboxStore outbox, IOutboxPublisher publisher, DispatcherOptions options, TimeProvider time,
    ILogger<OutboxRelayService> logger) : BackgroundService
{
    private const int BatchSize = 100;

    /// <summary>Relays one batch; returns its size.</summary>
    public async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<OutboxMessage> batch = await outbox.ReadUnpublishedAsync(BatchSize, cancellationToken).ConfigureAwait(false);
        if (batch.Count == 0) return 0;
        await publisher.PublishAsync(batch, cancellationToken).ConfigureAwait(false);
        await outbox.MarkPublishedAsync(batch.Select(m => m.Id).ToList(), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
        DispatcherLog.OutboxPublished(logger, batch.Count);
        return batch.Count;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var backoff = new RelayBackoff(options.IdleDelayMin, options.IdleDelayMax);
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan delay;
            try
            {
                if (await RunOnceAsync(stoppingToken).ConfigureAwait(false) > 0)
                {
                    backoff.Reset();
                    continue;
                }
                delay = backoff.NextIdle();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                DispatcherLog.Backoff(logger, "outbox_failed", ErrorCodes.For(e));
                delay = backoff.NextAfterFailure();
            }
            await Task.Delay(delay, time, stoppingToken).ConfigureAwait(false);
        }
    }
}
