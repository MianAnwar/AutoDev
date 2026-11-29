using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AutoDev.Contracts.Catalog;
using AutoDev.Contracts.Tests.Support;
using AutoDev.Contracts.Temporal;
using Google.Protobuf;
using Temporalio.Api.Common.V1;
using Temporalio.Converters;

namespace AutoDev.Contracts.Tests.Serialization;

/// <summary>
/// Every workflow and activity I/O record, and every outcome variant, round-trips through Temporal's default data
/// converter without loss, stays under the 256 KB payload limit, and serializes enums by name.
/// </summary>
public sealed class RoundTripTests
{
    public static TheoryData<string> SampleNames() => new(Samples.All().Select(s => s.Name));

    [Theory]
    [MemberData(nameof(SampleNames))]
    public void Sample_round_trips_through_the_default_data_converter(string name)
    {
        object value = Samples.All().Single(s => s.Name == name).Value;
        IPayloadConverter converter = DataConverter.Default.PayloadConverter;

        var first = converter.ToPayload(value);
        object? back = converter.ToValue(first, value.GetType());
        var second = converter.ToPayload(back);

        Assert.NotNull(back);
        Assert.Equal(first.Data.ToStringUtf8(), second.Data.ToStringUtf8());
        PayloadGuard.EnsureWithinLimit(value);
    }

    [Fact]
    public void Every_activity_input_and_output_type_has_a_sample()
    {
        var sampled = Samples.All().Select(s => s.Value.GetType()).ToHashSet();
        var missing = ActivityCatalog.All
            .SelectMany(a => new[] { a.InputType, a.OutputType })
            .Where(t => t != typeof(void) && !sampled.Contains(t))
            .Select(t => t.Name)
            .Distinct()
            .ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_outcome_variant_has_a_sample()
    {
        string[] names = Samples.All().Select(s => s.Name).ToArray();
        foreach (Type kind in new[] { typeof(Phases.IntakeOutcomeKind), typeof(Phases.InvestigationOutcomeKind), typeof(Phases.PlanningOutcomeKind),
                     typeof(Phases.ImplOutcomeKind), typeof(Phases.VerifyOutcomeKind), typeof(Phases.PublishOutcomeKind), typeof(Phases.LearningOutcomeKind) })
        {
            string prefix = kind.Name.Replace("OutcomeKind", "Outcome").Replace("PublishOutcome", "PrPublication");
            foreach (string variant in Enum.GetNames(kind)) Assert.Contains($"{prefix}.{variant}", names);
        }
    }

    [Fact]
    public void Every_contract_enum_serializes_by_name()
    {
        var unconverted = typeof(ArtifactRef).Assembly.GetTypes()
            .Where(t => t.IsEnum && t.IsPublic)
            .Where(t => t.GetCustomAttribute<JsonConverterAttribute>()?.ConverterType?.Name.StartsWith("JsonStringEnumConverter", StringComparison.Ordinal) != true)
            .Select(t => t.Name)
            .ToList();
        Assert.Empty(unconverted);
        string json = Encoding.UTF8.GetString(DataConverter.Default.PayloadConverter.ToPayload(new Cases.CaseAck("AD-2026-000001", Model.CaseStateName.InReview)).Data.Span);
        Assert.Contains("\"InReview\"", json);
    }

    [Fact]
    public void Snapshot_upcasts_its_own_version_and_rejects_newer_ones()
    {
        Cases.CaseSnapshot snapshot = Samples.Snapshot;
        Assert.Same(snapshot, snapshot.Upcast());
        Assert.Throws<NotSupportedException>(() => (snapshot with { SchemaVersion = 99 }).Upcast());
        Assert.Throws<NotSupportedException>(() => (snapshot with { SchemaVersion = 0 }).Upcast());
    }

    [Fact]
    public void A_schema_1_snapshot_upcasts_to_a_verified_start()
    {
        // A schema 1 payload has no StartVerified member: it only ever came from continue-as-new of a verified case.
        Cases.CaseSnapshot current = Samples.Snapshot with { StartVerified = false };
        IPayloadConverter converter = DataConverter.Default.PayloadConverter;
        var json = JsonNode.Parse(converter.ToPayload(current with { SchemaVersion = 1 }).Data.ToStringUtf8())!.AsObject();
        Assert.True(json.Remove(nameof(Cases.CaseSnapshot.StartVerified)));
        Payload payload = converter.ToPayload(current);
        payload.Data = ByteString.CopyFromUtf8(json.ToJsonString());
        var old = (Cases.CaseSnapshot)converter.ToValue(payload, typeof(Cases.CaseSnapshot))!;
        Assert.Equal((1, false), (old.SchemaVersion, old.StartVerified));

        Cases.CaseSnapshot upcast = old.Upcast();
        Assert.Equal((Cases.CaseSnapshot.CurrentSchemaVersion, true), (upcast.SchemaVersion, upcast.StartVerified));
        // Nothing else changes.
        Assert.Equal(converter.ToPayload(current with { StartVerified = true }).Data.ToStringUtf8(), converter.ToPayload(upcast).Data.ToStringUtf8());

        // A snapshot written by this assembly keeps whatever it says: a fresh run starts unverified.
        Assert.Equal(2, Cases.CaseSnapshot.CurrentSchemaVersion);
        Assert.False(current.Upcast().StartVerified);
        Assert.False(new Cases.CaseSnapshot { State = Model.CaseStateName.Received }.Upcast().StartVerified);
    }
}
