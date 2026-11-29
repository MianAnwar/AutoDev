namespace AutoDev.Dispatcher;

/// <summary>Settings of <c>autodev-dispatcher</c> (<c>AutoDev:Dispatcher</c>, spec Sections 3.1, 10.1 and 10.5).</summary>
public sealed class DispatcherOptions
{
    /// <summary>The configuration section.</summary>
    public const string Section = "AutoDev:Dispatcher";

    /// <summary>The section of the envelope signing key (<c>KeyId</c>, <c>KeyUri</c>).</summary>
    public const string EnvelopeKeySection = "AutoDev:Dispatcher:EnvelopeKey";

    /// <summary>The tenant of this deployment (case IDs, inbox rows, kill-switch scope).</summary>
    public string Tenant { get; set; } = "";

    /// <summary>Rows claimed per poll.</summary>
    public int BatchSize { get; set; } = 16;

    /// <summary>Rows relayed concurrently (spec Section 10.1: 16 per pod).</summary>
    public int Concurrency { get; set; } = 16;

    /// <summary>How long a claimed row stays leased; also the retry delay (the store's not-before) of a row that failed.</summary>
    public TimeSpan LeaseFor { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Poll backoff bounds when the inbox is empty or a dependency is down.</summary>
    public TimeSpan IdleDelayMin { get; set; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan IdleDelayMax { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Lifetime of dispatcher-signed envelopes (at most 72 h; verified when the workflow task runs).</summary>
    public TimeSpan EnvelopeLifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How often expired inbox rows are purged.</summary>
    public TimeSpan PurgeInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>How often expired actor tokens are cleared from undispatched rows (tokens live at most 5 minutes).</summary>
    public TimeSpan ActorTokenPurgeInterval { get; set; } = TimeSpan.FromMinutes(1);
}
