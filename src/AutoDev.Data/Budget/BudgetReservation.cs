using AutoDev.Contracts.Model;

namespace AutoDev.Data.Budget;

/// <summary>
/// A worst-case reservation before an LLM call or agent turn (spec Sections 10.10 and 11.4):
/// (maximum input estimate x $4 + max_tokens x $20) / 1M. Idempotent by <paramref name="IdempotencyKey"/>.
/// </summary>
public sealed record BudgetReservation(
    string Tenant,
    string CaseId,
    string Step,
    string IdempotencyKey,
    decimal ReserveUsd,
    LlmLane Lane,
    DateTimeOffset Now,
    string? Team = null,
    string? Lob = null,
    string? Repo = null);
