using System.Globalization;
using System.Text.RegularExpressions;
using AutoDev.Contracts.Model;

namespace AutoDev.Sandbox.Controller.Provisioning;

/// <summary>
/// Label and annotation keys on sandbox pods. The case and run labels drive release-by-case and the TTL reaper; the
/// runner label selects which runner deployment the ingress NetworkPolicy admits; the egress label selects the mirror
/// egress policy (deploy/sandbox).
/// </summary>
public static partial class SandboxLabels
{
    public const string AppName = "app.kubernetes.io/name";
    public const string AppNameValue = "autodev-sandbox";
    public const string Tenant = "autodev.io/tenant";
    public const string CaseId = "autodev.io/case-id";
    public const string RunId = "autodev.io/run-id";
    public const string Attempt = "autodev.io/attempt";
    public const string Mode = "autodev.io/mode";
    public const string Runner = "autodev.io/runner";
    public const string Egress = "autodev.io/egress";
    public const string State = "autodev.io/state";

    /// <summary>Annotation: when the pod expires (ISO 8601, UTC).</summary>
    public const string ExpiresAt = "autodev.io/expires-at";

    /// <summary>Annotation: the pod's TTL in seconds.</summary>
    public const string TtlSeconds = "autodev.io/ttl-seconds";

    /// <summary>Annotation: the image digest the pod runs.</summary>
    public const string ImageDigest = "autodev.io/image-digest";

    public const string EgressMirror = "mirror";
    public const string EgressNone = "none";
    public const string StatePreparing = "preparing";
    public const string StateReady = "ready";

    /// <summary>The label value of a workspace mode.</summary>
    public static string ModeValue(SandboxMode mode) => mode switch
    {
        SandboxMode.ReadOnly => "read-only",
        SandboxMode.TestsOverlay => "tests-overlay",
        SandboxMode.Writable => "writable",
        _ => "verify",
    };

    /// <summary>The workspace mode of a label value.</summary>
    public static SandboxMode ParseMode(string? value) => value switch
    {
        "read-only" => SandboxMode.ReadOnly,
        "tests-overlay" => SandboxMode.TestsOverlay,
        "writable" => SandboxMode.Writable,
        _ => SandboxMode.Verify,
    };

    /// <summary>The runner deployment that may reach the pod (spec Section 3.2 Z4: ingress only from the leasing runner).</summary>
    public static string RunnerValue(SandboxMode mode) => mode switch
    {
        SandboxMode.ReadOnly or SandboxMode.TestsOverlay => "explore",
        SandboxMode.Writable => "implement",
        _ => "verify",
    };

    /// <summary>Formats an expiry annotation.</summary>
    public static string FormatTime(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Parses an expiry annotation.</summary>
    public static DateTimeOffset? ParseTime(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset time) ? time : null;

    /// <summary>True when <paramref name="value"/> is a valid, non-empty Kubernetes label value.</summary>
    public static bool IsValue(string value) => LabelValue().IsMatch(value);

    /// <summary>Throws unless <paramref name="value"/> is a valid Kubernetes label value.</summary>
    public static string RequireValue(string value, string name) =>
        IsValue(value) ? value : throw new ArgumentException($"{name} is not a valid label value", name);

    [GeneratedRegex("^[A-Za-z0-9]([A-Za-z0-9_.-]{0,61}[A-Za-z0-9])?$")]
    private static partial Regex LabelValue();
}
