using System.Text;
using AutoDev.Contracts.Activities;
using AutoDev.Data.Artifacts;
using AutoDev.Policy.Changesets;
using AutoDev.Policy.Evaluation;
using Microsoft.Extensions.Logging;
using Temporalio.Activities;

namespace AutoDev.Policy.Activities;

/// <summary>
/// <see cref="IChangesetValidationActivities"/> on <c>autodev.verify</c> (spec Section 5.3): the authoritative check on
/// the exact <c>impl.changeset</c>, run in verification and again in publish. The PEP is only an early warning.
/// </summary>
public sealed class ChangesetValidationActivities(IPolicySource policySource, IArtifactStore artifacts, ILogger<ChangesetValidationActivities> logger)
    : IChangesetValidationActivities
{
    /// <inheritdoc />
    public async Task<ChangesetValidation> ValidateChangesetAsync(ChangesetValidationRequest request)
    {
        CancellationToken ct = ActivityExecutionContext.HasCurrent ? ActivityExecutionContext.Current.CancellationToken : CancellationToken.None;
        string text = Encoding.UTF8.GetString(await artifacts.GetContentAsync(request.ChangesetRef, ct));

        ParsedDiff diff;
        try
        {
            diff = UnifiedDiffParser.Parse(text);
        }
        catch (FormatException)
        {
            // What cannot be read is rejected, never skipped.
            PolicyLog.ChangesetRejected(logger, request.Scope.CaseId, request.Stage.ToString(), 1, PolicyViolationCodes.Unparseable);
            return new ChangesetValidation(false, [new ChangesetViolation(PolicyViolationCodes.Unparseable, "*")], 0, 0);
        }

        var facts = new ChangesetFacts(request.Pin.Repo.FullName(), request.ApprovedScope, request.NewFiles, request.PlannedDependencies,
            request.AllowedModeChanges ?? []);
        PolicyResult<IReadOnlyList<ChangesetViolation>> result = new ChangesetValidator(new PolicyEvaluator(policySource.Current)).Validate(diff, facts);
        IReadOnlyList<ChangesetViolation> violations = result.Value;
        if (violations.Count > 0)
            PolicyLog.ChangesetRejected(logger, request.Scope.CaseId, request.Stage.ToString(), violations.Count,
                string.Join(',', violations.Select(v => v.Code).Distinct()));
        return new ChangesetValidation(violations.Count == 0, violations, diff.Files.Count, diff.DiffLines);
    }
}
