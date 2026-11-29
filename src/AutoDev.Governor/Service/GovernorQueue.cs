using System.Threading.Channels;
using AutoDev.Contracts;

namespace AutoDev.Governor.Service;

/// <summary>A PR to (re-)evaluate, and when the triggering event arrived (for the check-latency SLO).</summary>
public sealed record GovernorJob(RepoId Repo, int Number, DateTimeOffset ReceivedAt);

/// <summary>
/// The in-process queue between the webhook receiver and the worker. When it is full the oldest job is dropped: the
/// 10-minute reconciler re-evaluates every open PR anyway.
/// </summary>
public sealed class GovernorQueue
{
    private readonly Channel<GovernorJob> _channel = Channel.CreateBounded<GovernorJob>(new BoundedChannelOptions(10_000)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = false,
    });

    /// <summary>Queues a job (never blocks).</summary>
    public void Enqueue(GovernorJob job) => _channel.Writer.TryWrite(job);

    /// <summary>The jobs, as they arrive.</summary>
    public IAsyncEnumerable<GovernorJob> ReadAllAsync(CancellationToken cancellationToken) => _channel.Reader.ReadAllAsync(cancellationToken);
}
