using AutoDev.Sandbox.Protocol;

namespace AutoDev.Sandbox.Daemon.Security;

/// <summary>The tool-facing operations <c>sandboxd</c> gates by workspace mode.</summary>
public enum SandboxOperation
{
    Read,
    WriteFile,
    Edit,
    RunBuild,
    RunTests,
    RunFormat,
    RunCommand,
    CapturePatch,
    ExtractChangeset,
    Verify,
}

/// <summary>
/// Which operations each workspace mode allows (spec Section 5.3 tool lists). The PEP in the agent runner checks first;
/// <c>sandboxd</c> re-checks so a compromised or buggy runner still cannot write in a read-only pod.
/// </summary>
public static class WorkspaceModePolicy
{
    /// <summary>True when <paramref name="mode"/> allows <paramref name="operation"/>.</summary>
    public static bool Allows(WorkspaceMode mode, SandboxOperation operation) => mode switch
    {
        // Investigator and ImpactAnalyst: read tools only.
        WorkspaceMode.ReadOnly => operation is SandboxOperation.Read or SandboxOperation.CapturePatch or SandboxOperation.ExtractChangeset,
        // Reproducer: read tools, write_test_file (tests/** globs), run_build, run_tests.
        WorkspaceMode.TestsOverlay => operation is SandboxOperation.Read or SandboxOperation.WriteFile or SandboxOperation.RunBuild
            or SandboxOperation.RunTests or SandboxOperation.CapturePatch or SandboxOperation.ExtractChangeset,
        // Implementer: everything except the verification run.
        WorkspaceMode.Writable => operation is not SandboxOperation.Verify,
        // verify-runner and ConfirmRepro: read, build, tests and Verify; the changeset arrives only through ApplyPatch.
        WorkspaceMode.Verify => operation is SandboxOperation.Read or SandboxOperation.RunBuild or SandboxOperation.RunTests
            or SandboxOperation.Verify or SandboxOperation.CapturePatch or SandboxOperation.ExtractChangeset,
        _ => false,
    };
}
