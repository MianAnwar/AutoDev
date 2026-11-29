using System.Diagnostics;
using OpenTelemetry;

namespace AutoDev.Observability;

/// <summary>
/// Turns the <see cref="AutoDevTracingInterceptor.CaseLinkTag"/> on a phase run's root span into a span link to the case
/// context, then removes the tag (spec Section 7.2: "a span link to the case root"). Register before any exporter.
/// </summary>
public sealed class CaseLinkProcessor : BaseProcessor<Activity>
{
    /// <inheritdoc />
    public override void OnStart(Activity data)
    {
        if (data.GetTagItem(AutoDevTracingInterceptor.CaseLinkTag) is not string traceparent) return;
        data.SetTag(AutoDevTracingInterceptor.CaseLinkTag, null);
        if (ActivityContext.TryParse(traceparent, null, isRemote: true, out ActivityContext context))
            data.AddLink(new ActivityLink(context));
    }
}
