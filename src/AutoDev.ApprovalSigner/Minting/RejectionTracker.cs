namespace AutoDev.ApprovalSigner.Minting;

/// <summary>
/// Counts signer rejections per identity in a sliding window (spec Section 8.5: five rejections in 10 minutes from one
/// identity raise a P2 alert). Per replica; the ledger keeps the complete record.
/// </summary>
public sealed class RejectionTracker(SignerOptions options)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _byIdentity = new(StringComparer.Ordinal);

    /// <summary>Records a rejection and returns the count inside the window, including this one.</summary>
    public int Record(string identity, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (!_byIdentity.TryGetValue(identity, out Queue<DateTimeOffset>? times)) _byIdentity[identity] = times = new Queue<DateTimeOffset>();
            times.Enqueue(now);
            while (times.Count > 0 && now - times.Peek() > options.RejectionWindow) times.Dequeue();
            if (_byIdentity.Count > 10_000) Prune(now);
            return times.Count;
        }
    }

    /// <summary>True when <paramref name="count"/> reaches the alert threshold exactly (alert once per burst).</summary>
    public bool IsAlert(int count) => count == options.RejectionAlertThreshold;

    private void Prune(DateTimeOffset now)
    {
        foreach (string key in _byIdentity.Where(p => p.Value.Count == 0 || now - p.Value.Last() > options.RejectionWindow).Select(p => p.Key).ToList())
            _byIdentity.Remove(key);
    }
}
