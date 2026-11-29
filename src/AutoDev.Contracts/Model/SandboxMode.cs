using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>Sandbox workspace modes (spec Sections 3.1 and 5.3).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SandboxMode>))]
public enum SandboxMode
{
    /// <summary>Investigator and ImpactAnalyst.</summary>
    ReadOnly,
    /// <summary>Reproducer: writable overlay limited to <c>tests/**</c>.</summary>
    TestsOverlay,
    /// <summary>Implementer: writable overlay at the pinned SHA.</summary>
    Writable,
    /// <summary><c>verify-runner</c> and <c>ConfirmRepro</c>: fresh pod, restored the same way.</summary>
    Verify,
}
