using System.Text.Json.Serialization;

namespace AutoDev.Contracts.Model;

/// <summary>LLM gateway priority lanes (spec Section 10.3).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LlmLane>))]
public enum LlmLane
{
    /// <summary>Intake, triage, clarification, probes: 2 s wait budget.</summary>
    P0,
    /// <summary>Diagnosis, planning, critique, review, PR text: 30 s wait budget.</summary>
    P1,
    /// <summary>Agent turns: fair share by case.</summary>
    P2,
    /// <summary>Shadow replays and evals: only below 50% utilization.</summary>
    P3,
}
