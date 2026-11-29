using AutoDev.Contracts.Activities;
using AutoDev.Sandbox.Controller.Verification;

namespace AutoDev.Sandbox.Controller.Activities;

/// <summary>
/// <see cref="IVerifyActivities"/> on <c>autodev.verify</c> (<c>verify-runner</c>; spec Sections 2.3 rows 17 and 26).
/// Registered by interface type (F-NOTES).
/// </summary>
public sealed class VerifyActivities(VerificationRunner runner) : IVerifyActivities
{
    /// <inheritdoc />
    public Task<ReproConfirmation> ConfirmReproAsync(ReproConfirmRequest request) => runner.ConfirmReproAsync(request, ActivityScope.CancellationToken);

    /// <inheritdoc />
    public Task<VerificationResult> RunVerificationAsync(VerificationRequest request) => runner.RunVerificationAsync(request, ActivityScope.CancellationToken);
}
