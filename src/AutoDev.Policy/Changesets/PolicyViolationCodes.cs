using AutoDev.Contracts.Activities;

namespace AutoDev.Policy.Changesets;

/// <summary>
/// Rejection codes <c>ValidateChangeset</c> adds to <see cref="ChangesetViolationCodes"/> (spec Sections 5.3 and 9.1):
/// test weakening, secrets, diff-size limits, and generated or lock files outside the plan.
/// </summary>
public static class PolicyViolationCodes
{
    public const string TestWeakening = "test_weakening";
    public const string Secret = "secret";
    public const string DiffTooLarge = "diff_too_large";
    public const string TooManyFiles = "too_many_files";
    public const string GeneratedFile = "generated_file";
    public const string LockFile = "lock_file";
    public const string BuildLogic = "build_logic";
    public const string Unparseable = "unparseable";
}
