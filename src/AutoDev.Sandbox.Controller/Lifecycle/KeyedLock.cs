namespace AutoDev.Sandbox.Controller.Lifecycle;

/// <summary>
/// One async lock per key (an agent run ID), so a retried or duplicated acquire of the same run waits for the one in
/// progress instead of destroying its half-prepared pod. Entries are removed when their last user leaves.
/// </summary>
internal sealed class KeyedLock
{
    private readonly Dictionary<string, (SemaphoreSlim Gate, int Users)> _gates = new(StringComparer.Ordinal);

    /// <summary>Waits for the lock of <paramref name="key"/>; disposing the result releases it.</summary>
    public async Task<IDisposable> EnterAsync(string key, CancellationToken cancellationToken)
    {
        SemaphoreSlim gate;
        lock (_gates)
        {
            (gate, int users) = _gates.TryGetValue(key, out (SemaphoreSlim, int) entry) ? entry : (new SemaphoreSlim(1, 1), 0);
            _gates[key] = (gate, users + 1);
        }
        try
        {
            await gate.WaitAsync(cancellationToken);
        }
        catch
        {
            Leave(key, entered: false);
            throw;
        }
        return new Releaser(this, key);
    }

    private void Leave(string key, bool entered)
    {
        lock (_gates)
        {
            (SemaphoreSlim gate, int users) = _gates[key];
            if (entered) gate.Release();
            if (users > 1)
            {
                _gates[key] = (gate, users - 1);
                return;
            }
            _gates.Remove(key);
            gate.Dispose();
        }
    }

    private sealed class Releaser(KeyedLock owner, string key) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) owner.Leave(key, entered: true);
        }
    }
}
