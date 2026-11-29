using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AutoDev.Edge.Security.Inbox;

/// <summary>DI for <see cref="InboxWriter"/> (ingress and the portal's written reasons). Requires <c>AddAutoDevData</c>.</summary>
public static class InboxRegistration
{
    /// <summary>Registers the raw payload store and the writer.</summary>
    public static IServiceCollection AddInboxWriter(this IServiceCollection services)
    {
        services.TryAddSingleton<IRawPayloadStore, BlobRawPayloadStore>();
        services.TryAddSingleton<InboxWriter>();
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }
}
