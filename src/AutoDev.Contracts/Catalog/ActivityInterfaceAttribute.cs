namespace AutoDev.Contracts.Catalog;

/// <summary>
/// Marks an activity contract interface: its task queue and the group that implements it. Workers register an
/// interface with <c>ApplyTemporalActivities&lt;IFoo&gt;()</c> (DI) or <c>AddAllActivities(typeof(IFoo), impl)</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Interface, Inherited = false)]
public sealed class ActivityInterfaceAttribute(string taskQueue, string implementedBy) : Attribute
{
    /// <summary>The task queue every activity of the interface runs on.</summary>
    public string TaskQueue { get; } = taskQueue;

    /// <summary>The implementing group, for example <c>G2 integrations</c>.</summary>
    public string ImplementedBy { get; } = implementedBy;
}
