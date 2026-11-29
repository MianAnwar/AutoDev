using System.Collections;
using System.Diagnostics;
using System.Reflection;
using AutoDev.Observability;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using Temporalio.Exceptions;

namespace AutoDev.Contracts.Tests.Observability;

/// <summary>Telemetry hygiene (spec Sections 7.3, 7.7 and 11.5): metadata only, never exception text.</summary>
public sealed class HygieneTests
{
    private const string Canary = "PHI-CANARY-MRN-0042";

    [Fact]
    public void Exception_events_are_sanitized_at_the_source_and_status_descriptions_cleared()
    {
        using var sanitizer = ExceptionTagSanitizer.Register();
        using var listener = Listen();
        using Activity span = AutoDevTelemetry.Source.StartActivity("autodev.dlp.scan")!;
        span.AddException(new ApplicationFailureException(Canary, errorType: "DlpBlocked"));
        span.SetTag(TelemetryAttributes.ExceptionMessage, Canary);
        span.SetStatus(ActivityStatusCode.Error, Canary);
        span.Stop();

        new ExceptionScrubbingProcessor().OnEnd(span);

        Assert.True(span.Recorded);
        Assert.Null(span.StatusDescription);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Null(span.GetTagItem(TelemetryAttributes.ExceptionMessage));
        ActivityEvent exception = Assert.Single(span.Events);
        Assert.Contains(exception.Tags, t => t.Key == TelemetryAttributes.ExceptionType);
        Assert.Contains(exception.Tags, t => t.Key == TelemetryAttributes.ErrorCode && (string?)t.Value == "DlpBlocked");
        Assert.DoesNotContain(exception.Tags, t => t.Value?.ToString()?.Contains(Canary) == true);
    }

    [Fact]
    public void Span_with_unsanitized_exception_text_is_dropped()
    {
        using var listener = Listen();
        using Activity span = AutoDevTelemetry.Source.StartActivity("autodev.redaction.scan")!;
        span.AddException(new InvalidOperationException(Canary));       // no sanitizer listener registered
        span.Stop();

        new ExceptionScrubbingProcessor().OnEnd(span);

        Assert.False(span.Recorded);
    }

    [Fact]
    public void Log_scrubber_keeps_type_and_code_and_clears_the_exception()
    {
        var captured = new List<(Exception?, List<KeyValuePair<string, object?>>)>();
        using (var factory = LoggerFactory.Create(b => b.AddOpenTelemetry(o =>
               {
                   o.AddProcessor(new ExceptionScrubbingLogProcessor());
                   o.AddProcessor(new Capture(captured));
               })))
        {
            factory.CreateLogger("test").LogError(new ApplicationFailureException(Canary, errorType: "SpendLimit"), "Step failed for {Step}", "plan");
        }

        (Exception? exception, List<KeyValuePair<string, object?>> attributes) = Assert.Single(captured);
        Assert.Null(exception);
        Assert.Contains(attributes, a => a.Key == TelemetryAttributes.ErrorCode && (string?)a.Value == "SpendLimit");
        Assert.Contains(attributes, a => a.Key == TelemetryAttributes.ExceptionType && ((string?)a.Value)!.EndsWith("ApplicationFailureException"));
        Assert.DoesNotContain(attributes, a => a.Value?.ToString()?.Contains(Canary) == true);
        var coded = new InvalidOperationException(Canary) { Data = { [ErrorCodes.DataKey] = "DetectorDown" } };
        Assert.Equal("DetectorDown", ErrorCodes.For(coded));
        Assert.Equal(nameof(InvalidOperationException), ErrorCodes.For(new InvalidOperationException(Canary)));
    }

    [Fact]
    public void Startup_fails_when_anthropic_telemetry_variables_are_set_naming_only_the_variables()
    {
        TelemetryGuards.FailIfAnthropicOtelVariablesPresent(new Hashtable { ["PATH"] = "/usr/bin" });
        var error = Assert.Throws<InvalidOperationException>(() => TelemetryGuards.FailIfAnthropicOtelVariablesPresent(
            new Hashtable { ["ANTHROPIC_OPEN_TELEMETRY_TRACES_CONTENT_MODE"] = "content", ["anthropic_open_telemetry_x"] = "1" }));
        Assert.Contains("ANTHROPIC_OPEN_TELEMETRY_TRACES_CONTENT_MODE", error.Message);
        Assert.DoesNotContain("content,", error.Message);
    }

    [Fact]
    public void Log_event_ids_are_unique_and_inside_their_group_range()
    {
        var ranges = LogEvents.Ranges.OrderBy(r => r.First).ToList();
        for (int i = 1; i < ranges.Count; i++) Assert.True(ranges[i].First > ranges[i - 1].Last, $"{ranges[i].Group} overlaps {ranges[i - 1].Group}");
        var ids = new HashSet<int>();
        foreach (Type group in typeof(LogEvents).GetNestedTypes())
        {
            LogEventRange range = LogEvents.Ranges.Single(r => r.Group == group.Name);
            foreach (FieldInfo field in group.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                int id = (int)field.GetValue(null)!;
                Assert.True(range.Contains(id), $"{group.Name}.{field.Name} = {id} is outside {range.First}-{range.Last}");
                Assert.True(ids.Add(id), $"{group.Name}.{field.Name} reuses {id}");
            }
        }
        Assert.Equal("Edge", LogEvents.RangeOf(LogEvents.Edge.IngressAcked).Group);
    }

    [Fact]
    public void Every_section_7_4_instrument_exists_once()
    {
        string[] expected =
        [
            "autodev.case.started", "autodev.case.transitions", "autodev.case.terminal", "autodev.case.lead_time", "autodev.case.machine_time",
            "autodev.case.cost_usd", "autodev.phase.duration", "autodev.gate.wait", "autodev.gate.validator_rejections", "autodev.llm.requests",
            "autodev.llm.tokens", "autodev.llm.cost_usd", "autodev.llm.cache_read_ratio", "autodev.llm.refusals", "autodev.llm.gateway.wait",
            "autodev.agent.turns", "autodev.agent.tool_calls", "autodev.agent.budget_stops", "autodev.guardrail.events", "autodev.verify.results",
            "autodev.sandbox.active", "autodev.sandbox.startup", "autodev.pr.outcomes", "autodev.governor.check_latency", "autodev.probe.results",
            "autodev.ledger.gaps",
        ];
        var names = typeof(AutoDevTelemetry).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => f.GetValue(null)).OfType<System.Diagnostics.Metrics.Instrument>().Select(i => i.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Superset(expected.ToHashSet(), names.ToHashSet());
        Assert.All(names, n => Assert.Equal(AutoDevTelemetry.Name, typeof(AutoDevTelemetry).GetField("Meter")!.GetValue(null) is System.Diagnostics.Metrics.Meter m ? m.Name : null));
    }

    private static ActivityListener Listen()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == AutoDevTelemetry.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    // Log records are pooled and reset after export, so the capture copies what it needs.
    private sealed class Capture(List<(Exception?, List<KeyValuePair<string, object?>>)> records) : BaseProcessor<LogRecord>
    {
        public override void OnEnd(LogRecord data) => records.Add((data.Exception, data.Attributes?.ToList() ?? []));
    }
}
