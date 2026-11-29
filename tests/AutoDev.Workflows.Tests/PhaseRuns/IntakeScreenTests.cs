using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Artifacts;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Model;
using AutoDev.Contracts.Phases;
using AutoDev.Workflows.Phases;
using AutoDev.Workflows.Tests.Support;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace AutoDev.Workflows.Tests.PhaseRuns;

/// <summary>
/// Intake fails closed on <c>content-safety-screen</c> (spec Sections 2.3 row 6, 5.2 and 9.1; review findings HYG-3 and
/// HYG-4): triage reads only the screened text; a refused or failed screen, or a missing screened text, withholds the whole
/// message; and every screen signal flags the case.
/// </summary>
public sealed class IntakeScreenTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 2, 14, 0, 0, TimeSpan.Zero);

    private static async Task<IntakeOutcome> IntakeAsync(PhaseHarness h, string caseId, int messages = 1)
    {
        IReadOnlyList<InboxRef> inbox = [.. Enumerable.Range(1, messages).Select(n => TestData.Inbox($"Ev000{n}", At))];
        PhaseInput input = await h.InputAsync(caseId, PhaseKind.Intake, [], new PhaseParameters { InboxRefs = inbox, Channel = TestData.Channel }, pinned: false);
        return await h.RunAsync((IntakeWorkflow wf) => wf.RunAsync(input), input);
    }

    private static bool Triaged(Scenario scenario) => scenario.Steps().Any(s => s.Step == LlmStepIds.IntakeTriage);

    [Fact]
    public async Task Triage_reads_the_screened_texts_never_the_redacted_ones()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i)));
        IntakeOutcome outcome = await IntakeAsync(h, "AD-2026-005001", messages: 2);

        IReadOnlyList<ArtifactRef> screenInputs = h.Scenario.InputsOf(LlmStepIds.ContentSafetyScreen);
        Assert.Equal(2, screenInputs.Count);
        Assert.All(screenInputs, r => Assert.Equal(ArtifactTypes.IntakeRedacted, r.Type));
        IReadOnlyList<ArtifactRef> triage = h.Scenario.InputsOf(LlmStepIds.IntakeTriage);
        Assert.DoesNotContain(triage, r => r.Type == ArtifactTypes.IntakeRedacted);
        Assert.Equal(2, triage.Count(r => r.Type == ArtifactTypes.IntakeScreened));
        Assert.Contains(triage, r => r.Type == ArtifactTypes.IntakeSafetyFlags);
        // A clean screen neither flags nor withholds anything.
        Assert.Equal(IntakeOutcomeKind.Ready, outcome.Kind);
        Assert.False(outcome.InjectionFlagged);
    }

    [Fact]
    public async Task A_missing_screened_text_withholds_the_message_from_triage_and_flags_the_case()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i, screened: 1)));
        IntakeOutcome outcome = await IntakeAsync(h, "AD-2026-005002", messages: 2);

        Assert.False(Triaged(h.Scenario));
        Assert.True(outcome.InjectionFlagged);
        Assert.Equal(IntakeOutcomeKind.OutOfScope, outcome.Kind);
        Assert.Equal(IntakeWorkflow.ScreenWithheldReason, outcome.OutOfScopeReason);
        Assert.NotNull(outcome.SafetyFlagsRef);
    }

    [Fact]
    public async Task A_refused_screen_quarantines_the_whole_message_and_flags_the_case()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(Screens.Refused));
        IntakeOutcome outcome = await IntakeAsync(h, "AD-2026-005003");

        // Nothing unscreened reaches a model, and the case goes to the triage owner instead of on to triage.
        Assert.False(Triaged(h.Scenario));
        Assert.True(outcome.InjectionFlagged);
        Assert.Equal(IntakeWorkflow.ScreenWithheldReason, outcome.OutOfScopeReason);
        Assert.Null(outcome.SafetyFlagsRef);
    }

    [Fact]
    public async Task A_screen_that_fails_validation_quarantines_the_whole_message_instead_of_failing_the_phase()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(Screens.SchemaInvalid));
        IntakeOutcome outcome = await IntakeAsync(h, "AD-2026-005004");

        Assert.False(Triaged(h.Scenario));
        Assert.True(outcome.InjectionFlagged);
        Assert.Equal(IntakeWorkflow.ScreenWithheldReason, outcome.OutOfScopeReason);
    }

    [Fact]
    public async Task An_unavailable_model_still_fails_the_phase_so_the_case_parks()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(_ => Task.FromException<LlmStepResult>(
            new ApplicationFailureException("down", errorType: ErrorTypes.LlmUnavailable, nonRetryable: true))));

        await Assert.ThrowsAsync<WorkflowFailedException>(() => IntakeAsync(h, "AD-2026-005005"));
        Assert.False(Triaged(h.Scenario));
    }

    [Fact]
    public async Task Missing_flags_flag_the_case()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i, flags: false)));
        IntakeOutcome outcome = await IntakeAsync(h, "AD-2026-005006");

        Assert.True(outcome.InjectionFlagged);
        Assert.Equal(IntakeOutcomeKind.Ready, outcome.Kind);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task Flags_that_raise_risk_flag_the_case_without_a_quarantine(bool injection, int riskDelta)
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i)).Flags(injection, riskDelta));
        IntakeOutcome outcome = await IntakeAsync(h, "AD-2026-005007");

        Assert.Null(outcome.QuarantineRef);
        Assert.True(outcome.InjectionFlagged);
    }

    [Fact]
    public async Task Unreadable_flags_flag_the_case()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i))
            .On<ArtifactFactsRequest, ArtifactFacts>(ActivityNames.ReadArtifactFacts, r => r.Artifact.Type != ArtifactTypes.IntakeSafetyFlags ? null
                : Task.FromException<ArtifactFacts>(new ApplicationFailureException("unsupported", errorType: ErrorTypes.BadRequest, nonRetryable: true))));
        IntakeOutcome outcome = await IntakeAsync(h, "AD-2026-005008");

        Assert.True(outcome.InjectionFlagged);
        Assert.Equal(IntakeOutcomeKind.Ready, outcome.Kind);
    }

    [Fact]
    public async Task The_injection_heuristics_flag_the_case_whatever_the_screen_says()
    {
        await using PhaseHarness h = await PhaseHarness.StartAsync(a => a.Screen(i => Screens.Written(i))
            .On<RedactionRequest, RedactionResult>(ActivityNames.RedactAndScan, r => Task.FromResult(new RedactionResult(r.RawRef,
                Screens.NewRef(ArtifactTypes.IntakeRedacted), Screens.NewRef(ArtifactTypes.IntakeRedactionReport), false, false, false,
                new Dictionary<string, int>(), InjectionSuspected: true))));
        IntakeOutcome outcome = await IntakeAsync(h, "AD-2026-005009");

        Assert.True(outcome.InjectionFlagged);
        Assert.Equal(IntakeOutcomeKind.Ready, outcome.Kind);
    }
}
