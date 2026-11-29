using AutoDev.Contracts.Catalog;
using Temporalio.Activities;

namespace AutoDev.Contracts.Activities;

/// <summary>
/// <c>ValidateChangeset</c> (spec Section 5.3): the authoritative deterministic check on the exact <c>impl.changeset</c>,
/// in verification and again in publish. Runs on <c>autodev.verify</c>.
/// </summary>
[ActivityInterface(TaskQueues.Verify, ImplementingGroups.Model)]
public interface IChangesetValidationActivities
{
    /// <summary>Rejects symlinks, gitlinks, submodule and unplanned mode changes, binary and LFS files, files over 256 KB, bidi and invisible Unicode, mixed-script identifiers, out-of-scope and protected paths.</summary>
    [Activity(ActivityNames.ValidateChangeset)]
    [ActivityPolicy(nameof(ActivityOptionsCatalog.ChangesetValidation), "deterministic for (changeset sha256, scope)")]
    Task<ChangesetValidation> ValidateChangesetAsync(ChangesetValidationRequest request);
}
