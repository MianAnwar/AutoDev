using System.Diagnostics;
using AutoDev.Contracts;
using OpenTelemetry.Context.Propagation;
using Temporalio.Activities;
using Temporalio.Api.Common.V1;
using Temporalio.Extensions.OpenTelemetry;
using Temporalio.Workflows;

namespace AutoDev.Observability;

/// <summary>
/// One trace per phase run (spec Sections 7.2, D17 and 11.5), built on <see cref="TracingInterceptor"/>. The stock
/// interceptor parents every child into the caller's trace, so all phases would join the multi-day case trace. This
/// subclass makes each phase child's <c>RunWorkflow:{Type}</c> span a new root: it ignores the inbound tracing header
/// of a phase workflow's start and instead tags the span with the case context, which <see cref="CaseLinkProcessor"/>
/// turns into a span link. It also adds <c>autodev.case_id</c> to workflow and activity spans.
/// </summary>
/// <remarks>
/// VERIFY(spec §7.2): the spec describes stripping the <c>_tracer-data</c> header on the parent's StartChildWorkflow.
/// Stripping happens before the child exists, so the link context would be lost; this uses the conservative fallback
/// instead: the header key comes from <see cref="TracingInterceptorOptions.HeaderKey"/> (never hard-coded), the parent
/// side is untouched, and the child decides. AutoDev.Contracts.Tests asserts distinct trace IDs per phase run and the
/// link back to the case.
/// </remarks>
public sealed class AutoDevTracingInterceptor : TracingInterceptor
{
    /// <summary>Temporary tag carrying the W3C traceparent of the case context; the link processor removes it.</summary>
    public const string CaseLinkTag = "autodev.link.traceparent";

    private readonly Func<string, bool> _startsNewTrace;

    /// <summary>Creates the interceptor. By default every phase workflow type starts a new trace.</summary>
    /// <param name="startsNewTrace">Workflow types whose runs start a new root trace.</param>
    public AutoDevTracingInterceptor(TracingInterceptorOptions? options = null, Func<string, bool>? startsNewTrace = null)
        : base(options) => _startsNewTrace = startsNewTrace ?? WorkflowTypes.IsPhase;

    /// <inheritdoc />
    protected override PropagationContext? HeadersToContext(IReadOnlyDictionary<string, Payload>? headers) =>
        IsPhaseStartHeader(headers) ? null : base.HeadersToContext(headers);

    /// <inheritdoc />
    protected override IEnumerable<KeyValuePair<string, object?>> CreateInWorkflowTags()
    {
        foreach (KeyValuePair<string, object?> tag in base.CreateInWorkflowTags()) yield return tag;
        if (WorkflowIds.TryParseCaseId(Workflow.Info.WorkflowId, out string? caseId)) yield return new(TelemetryAttributes.CaseId, caseId);
        if (_startsNewTrace(Workflow.Info.WorkflowType)
            && base.HeadersToContext(Workflow.Info.Headers) is { ActivityContext: { } parent } && parent != default)
        {
            yield return new(CaseLinkTag, Traceparent(parent));
        }
    }

    /// <inheritdoc />
    protected override IEnumerable<KeyValuePair<string, object?>> CreateInActivityTags()
    {
        foreach (KeyValuePair<string, object?> tag in base.CreateInActivityTags()) yield return tag;
        if (ActivityExecutionContext.HasCurrent
            && WorkflowIds.TryParseCaseId(ActivityExecutionContext.Current.Info.WorkflowId, out string? caseId))
        {
            yield return new(TelemetryAttributes.CaseId, caseId);
        }
    }

    /// <summary>The W3C <c>traceparent</c> of <paramref name="context"/>.</summary>
    public static string Traceparent(ActivityContext context) =>
        $"00-{context.TraceId.ToHexString()}-{context.SpanId.ToHexString()}-{(context.TraceFlags.HasFlag(ActivityTraceFlags.Recorded) ? "01" : "00")}";

    // Only the start headers of a phase run are ignored; signals, updates and activities keep their parents.
    private bool IsPhaseStartHeader(IReadOnlyDictionary<string, Payload>? headers) =>
        headers is not null && Workflow.InWorkflow && ReferenceEquals(headers, Workflow.Info.Headers) && _startsNewTrace(Workflow.Info.WorkflowType);
}
