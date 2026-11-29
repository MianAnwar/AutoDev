namespace AutoDev.Contracts.Catalog;

/// <summary>The default options and the idempotency rule of one activity (spec Sections 10.4 and 10.6).</summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class ActivityPolicyAttribute(string optionsName, string idempotency) : Attribute
{
    /// <summary>A property name of <see cref="ActivityOptionsCatalog"/>.</summary>
    public string OptionsName { get; } = optionsName;

    /// <summary>How a retry or redelivery is made safe.</summary>
    public string Idempotency { get; } = idempotency;
}
