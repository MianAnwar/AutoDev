namespace AutoDev.Observability;

/// <summary>Metric label names (spec Section 7.4). Cardinality is bounded; <c>caseId</c> is never a label.</summary>
public static class MetricLabels
{
    public const string Tenant = "tenant";
    public const string Channel = "channel";
    public const string Kind = "kind";
    public const string Lob = "lob";
    public const string From = "from";
    public const string To = "to";
    public const string Tier = "tier";
    public const string Repo = "repo";
    public const string TerminalState = "terminal_state";
    public const string Phase = "phase";
    public const string Outcome = "outcome";
    public const string Attempt = "attempt";
    public const string GateKind = "gate_kind";
    public const string Decision = "decision";
    public const string Reason = "reason";
    public const string Step = "step";
    public const string Model = "model";
    public const string Status = "status";
    public const string Type = "type";
    public const string Team = "team";
    public const string Category = "category";
    public const string Lane = "lane";
    public const string Agent = "agent";
    public const string Version = "version";
    public const string Tool = "tool";
    public const string Budget = "budget";
    public const string Result = "result";
    public const string FailToPass = "fail_to_pass";
    public const string Pool = "pool";
    public const string Image = "image";
    public const string Stage = "stage";
}
