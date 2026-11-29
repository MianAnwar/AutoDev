using System.Reflection;
using Temporalio.Activities;
using Temporalio.Workflows;

namespace AutoDev.Contracts.Catalog;

/// <summary>
/// Reflects every activity contract interface in this assembly into <see cref="ActivityDescriptor"/> rows. The CATALOG.md
/// activity table is generated from it, and tests check every row against the options catalog.
/// </summary>
public static class ActivityCatalog
{
    private static readonly Lazy<IReadOnlyList<ActivityDescriptor>> Rows = new(Build);

    /// <summary>Every activity contract interface, ordered by name.</summary>
    public static IReadOnlyList<Type> Interfaces { get; } = typeof(ActivityCatalog).Assembly.GetTypes()
        .Where(t => t.IsInterface && t.GetCustomAttribute<ActivityInterfaceAttribute>() is not null)
        .OrderBy(t => t.Name, StringComparer.Ordinal)
        .ToList();

    /// <summary>Every activity, grouped by interface in declaration order.</summary>
    public static IReadOnlyList<ActivityDescriptor> All => Rows.Value;

    /// <summary>The activity named <paramref name="activityName"/>.</summary>
    public static ActivityDescriptor Get(string activityName) =>
        All.FirstOrDefault(a => a.Name == activityName) ?? throw new ArgumentException($"Unknown activity {activityName}", nameof(activityName));

    /// <summary>A fresh copy of the activity's default options.</summary>
    public static ActivityOptions OptionsFor(string activityName) => ActivityOptionsCatalog.For(Get(activityName).OptionsName);

    private static List<ActivityDescriptor> Build()
    {
        var rows = new List<ActivityDescriptor>();
        foreach (Type iface in Interfaces)
        {
            ActivityInterfaceAttribute meta = iface.GetCustomAttribute<ActivityInterfaceAttribute>()!;
            foreach (MethodInfo method in iface.GetMethods().OrderBy(m => m.MetadataToken))
            {
                ActivityAttribute activity = method.GetCustomAttribute<ActivityAttribute>()
                    ?? throw new InvalidOperationException($"{iface.Name}.{method.Name} has no [Activity]");
                ActivityPolicyAttribute policy = method.GetCustomAttribute<ActivityPolicyAttribute>()
                    ?? throw new InvalidOperationException($"{iface.Name}.{method.Name} has no [ActivityPolicy]");
                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 1) throw new InvalidOperationException($"{iface.Name}.{method.Name} must take exactly one input record");
                Type output = method.ReturnType.IsGenericType ? method.ReturnType.GetGenericArguments()[0] : typeof(void);
                rows.Add(new ActivityDescriptor(activity.Name ?? method.Name, iface, method.Name, meta.TaskQueue, policy.OptionsName,
                    policy.Idempotency, meta.ImplementedBy, parameters[0].ParameterType, output));
            }
        }
        return rows;
    }
}
