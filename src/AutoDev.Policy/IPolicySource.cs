namespace AutoDev.Policy;

/// <summary>The current policy release. Every decision stamps <see cref="PolicyBundle.Version"/>.</summary>
public interface IPolicySource
{
    /// <summary>The loaded policy.</summary>
    PolicyBundle Current { get; }
}
