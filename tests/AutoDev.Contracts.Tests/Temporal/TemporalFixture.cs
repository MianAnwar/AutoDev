using Temporalio.Testing;

namespace AutoDev.Contracts.Tests.Temporal;

/// <summary>
/// One time-skipping test server for the whole collection (the environment is not thread-safe, so the collection runs
/// serially). The server binary downloads from temporal.download on first use.
/// </summary>
public sealed class TemporalFixture : IAsyncLifetime
{
    private WorkflowEnvironment? _env;

    public async ValueTask InitializeAsync() => _env = await WorkflowEnvironment.StartTimeSkippingAsync();

    public Task<WorkflowEnvironment> GetEnvironmentAsync() =>
        Task.FromResult(_env ?? throw new InvalidOperationException("Temporal test environment did not start"));

    public async ValueTask DisposeAsync()
    {
        if (_env is not null) await _env.ShutdownAsync();
    }
}

/// <summary>Collection that shares <see cref="TemporalFixture"/> and runs serially.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TemporalCollection : ICollectionFixture<TemporalFixture>
{
    public const string Name = "temporal";
}
