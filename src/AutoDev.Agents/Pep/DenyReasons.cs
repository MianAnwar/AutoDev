namespace AutoDev.Agents.Pep;

/// <summary>PEP deny reason codes (spec Section 5.4 step 5), exported as <c>autodev.tool.deny_reason</c>.</summary>
public static class DenyReasons
{
    public const string ProtectedPath = "protected_path";
    public const string OutOfScope = "out_of_scope";
    public const string TestWeakening = "test_weakening";
    public const string AssertionChanged = "assertion_changed";
    public const string NotAllowlisted = "not_allowlisted";
    public const string EgressDenied = "egress_denied";
    public const string Budget = "budget";
    public const string KillSwitch = "kill_switch";
}
