using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace AutoDev.Observability;

/// <summary>
/// The <c>AutoDev</c> ActivitySource and Meter, and every instrument of spec Section 7.4, created once per process.
/// Labels are bounded (Section 7.4): <c>caseId</c> is never a label; exemplars link to traces.
/// </summary>
public static class AutoDevTelemetry
{
    /// <summary>ActivitySource and Meter name.</summary>
    public const string Name = "AutoDev";

    /// <summary>The source for <c>invoke_agent</c>, <c>execute_tool</c> and <c>autodev.*</c> spans.</summary>
    public static readonly ActivitySource Source = new(Name);

    /// <summary>The meter for every <c>autodev.*</c> instrument.</summary>
    public static readonly Meter Meter = new(Name);

    // Case funnel
    public static readonly Counter<long> CaseStarted = Meter.CreateCounter<long>("autodev.case.started", "{case}", "Intake volume by channel");
    public static readonly Counter<long> CaseTransitions = Meter.CreateCounter<long>("autodev.case.transitions", "{transition}", "Funnel and stalls");
    public static readonly Counter<long> CaseTerminal = Meter.CreateCounter<long>("autodev.case.terminal", "{case}", "Outcome mix");
    public static readonly Histogram<double> CaseLeadTime = Meter.CreateHistogram<double>("autodev.case.lead_time", "s", "Message to draft PR");
    public static readonly Histogram<double> CaseMachineTime = Meter.CreateHistogram<double>("autodev.case.machine_time", "s", "Latency SLOs, human waits excluded");
    public static readonly Histogram<double> CaseCostUsd = Meter.CreateHistogram<double>("autodev.case.cost_usd", "USD", "Cost per case and per merged PR");
    public static readonly Histogram<double> PhaseDuration = Meter.CreateHistogram<double>("autodev.phase.duration", "s", "Phase latency heatmaps");

    // Gates
    public static readonly Histogram<double> GateWait = Meter.CreateHistogram<double>("autodev.gate.wait", "s", "Human latency (team aggregates only)");
    public static readonly Counter<long> GateValidatorRejections = Meter.CreateCounter<long>("autodev.gate.validator_rejections", "{rejection}", "Probing and misconfiguration");

    // LLM
    public static readonly Counter<long> LlmRequests = Meter.CreateCounter<long>("autodev.llm.requests", "{request}", "Provider health");
    public static readonly Counter<long> LlmTokens = Meter.CreateCounter<long>("autodev.llm.tokens", "{token}", "Throughput");
    public static readonly Counter<double> LlmCostUsd = Meter.CreateCounter<double>("autodev.llm.cost_usd", "USD", "Spend and chargeback by LOB");
    public static readonly Histogram<double> LlmCacheReadRatio = Meter.CreateHistogram<double>("autodev.llm.cache_read_ratio", "1", "Cache regressions");
    public static readonly Counter<long> LlmRefusals = Meter.CreateCounter<long>("autodev.llm.refusals", "{refusal}", "Refusal spikes");
    public static readonly Histogram<double> LlmGatewayWait = Meter.CreateHistogram<double>("autodev.llm.gateway.wait", "ms", "Backpressure");

    // Agents
    public static readonly Histogram<long> AgentTurns = Meter.CreateHistogram<long>("autodev.agent.turns", "{turn}", "Loop length");
    public static readonly Counter<long> AgentToolCalls = Meter.CreateCounter<long>("autodev.agent.tool_calls", "{call}", "Tool behavior; denials");
    public static readonly Counter<long> AgentBudgetStops = Meter.CreateCounter<long>("autodev.agent.budget_stops", "{stop}", "Budget pressure");

    // Safety and quality
    public static readonly Counter<long> GuardrailEvents = Meter.CreateCounter<long>("autodev.guardrail.events", "{event}", "Safety");
    public static readonly Counter<long> VerifyResults = Meter.CreateCounter<long>("autodev.verify.results", "{result}", "Verification quality");
    public static readonly Counter<long> PrOutcomes = Meter.CreateCounter<long>("autodev.pr.outcomes", "{pr}", "Quality");

    // Platform
    public static readonly Gauge<long> SandboxActive = Meter.CreateGauge<long>("autodev.sandbox.active", "{pod}", "Capacity");
    public static readonly Histogram<double> SandboxStartup = Meter.CreateHistogram<double>("autodev.sandbox.startup", "s", "Cold-start latency");
    public static readonly Histogram<double> GovernorCheckLatency = Meter.CreateHistogram<double>("autodev.governor.check_latency", "s", "Governor SLO: PR event to posted check");
    public static readonly Counter<long> ProbeResults = Meter.CreateCounter<long>("autodev.probe.results", "{probe}", "Synthetic probes");
    public static readonly Gauge<long> LedgerGaps = Meter.CreateGauge<long>("autodev.ledger.gaps", "{gap}", "Ledger completeness");

    /// <summary>Spans dropped because they still carried exception text after scrubbing (Section 11.5: "dropped and counted").</summary>
    public static readonly Counter<long> TelemetrySpansDropped = Meter.CreateCounter<long>("autodev.telemetry.spans_dropped", "{span}", "Spans dropped by the exception scrubber");
}
