using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>Verification in fresh pods on <c>autodev.verify</c> (<c>verify-runner</c>; spec Sections 2.3 rows 17 and 26).</summary>
[ActivityInterface(TaskQueues.Verify, ImplementingGroups.Sandbox)]
public interface IVerifyActivities
{
    /// <summary>Re-runs the repro test on base: must fail 3 of 3 by assertion.</summary>
    [Activity(ActivityNames.ConfirmRepro)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.VerificationRun), "deterministic for (patch, sha); result content-addressed")]
    Task<ReproConfirmation> ConfirmReproAsync(ReproConfirmRequest request);

    /// <summary>Build and tests with the base SHA's build-infrastructure files; test failures are results.</summary>
    [Activity(ActivityNames.RunVerification)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.VerificationRun), "report content-addressed")]
    Task<VerificationResult> RunVerificationAsync(VerificationRequest request);
}
