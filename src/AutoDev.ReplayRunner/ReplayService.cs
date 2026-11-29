using AutoDev.Contracts.Temporal;
using AutoDev.Workflows;
using AutoDev.Workflows.Hosting;
using Microsoft.Extensions.Options;
using Temporalio.Client;
using Temporalio.Worker;
using Temporalio.Workflows;

namespace AutoDev.ReplayRunner;

/// <summary>
/// Replays the bundled Workflows assembly against recent production histories (spec Sections 4.8 and 11.6):
/// <c>ListWorkflowHistoriesAsync(query)</c> fed into <c>WorkflowReplayer.ReplayWorkflowsAsync</c>. The runner holds a
/// read-only namespace key and codec access; CI never does.
/// </summary>
public sealed class ReplayService(IOptions<TemporalHostOptions> options, IConfiguration configuration, ILogger<ReplayService> logger) : IAsyncDisposable
{
    private readonly SemaphoreSlim _connect = new(1, 1);
    private ITemporalClient? _client;

    /// <summary>The workflow type names the bundled assembly can replay.</summary>
    public static IReadOnlyDictionary<string, Type> Types { get; } =
        WorkflowSets.All.ToDictionary(t => WorkflowDefinition.Create(t).Name ?? t.Name, StringComparer.Ordinal);

    /// <summary>Replays up to <paramref name="request"/>.Limit recent histories of one type.</summary>
    public async Task<ReplayReport> ReplayAsync(ReplayRequest request, CancellationToken cancellationToken)
    {
        if (!Types.ContainsKey(request.WorkflowType)) throw new ArgumentException("Unknown workflow type", nameof(request));
        int limit = Math.Clamp(request.Limit, 1, ReplayRequest.MaxLimit);
        ITemporalClient client = await ClientAsync();
        // The type comes from the allowlist above, so the visibility query cannot be injected.
        string query = $"WorkflowType = '{request.WorkflowType}'";
        var replayerOptions = new WorkflowReplayerOptions
        {
            Namespace = client.Options.Namespace,
            TaskQueue = "autodev-replay",
            DataConverter = client.Options.DataConverter,
        };
        foreach (Type type in WorkflowSets.All) replayerOptions.AddWorkflow(type);
        var replayer = new WorkflowReplayer(replayerOptions);

        int replayed = 0;
        var failed = new List<string>();
        IAsyncEnumerable<Temporalio.Common.WorkflowHistory> histories = client.ListWorkflowHistoriesAsync(query, new WorkflowListOptions { Limit = limit });
        await foreach (WorkflowReplayResult result in replayer.ReplayWorkflowsAsync(histories, throwOnReplayFailure: false, cancellationToken))
        {
            replayed++;
            if (result.ReplayFailure is not null) failed.Add(result.History.Id);
        }
        logger.LogInformation("Replayed {Count} {WorkflowType} histories; {Failed} failed", replayed, request.WorkflowType, failed.Count);
        return new ReplayReport(failed.Count == 0, replayed, failed);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _connect.Dispose();
        return ValueTask.CompletedTask;
    }

    private async Task<ITemporalClient> ClientAsync()
    {
        if (_client is not null) return _client;
        await _connect.WaitAsync();
        try
        {
            TemporalHostOptions o = options.Value;
            bool production = string.Equals(configuration["AutoDev:Mode"], "Production", StringComparison.OrdinalIgnoreCase);
            PayloadKeyRing keys = PayloadKeys.Load(o, production, logger);
            _client ??= await TemporalClient.ConnectAsync(new TemporalClientConnectOptions(o.Host)
            {
                Namespace = o.Namespace,
                ApiKey = o.ApiKey is { Length: > 0 } ? o.ApiKey : null,
                Tls = o.ApiKey is { Length: > 0 } ? new TlsOptions() : null,
                DataConverter = AutoDevDataConverter.Create(keys),
            });
            return _client;
        }
        finally
        {
            _connect.Release();
        }
    }
}
