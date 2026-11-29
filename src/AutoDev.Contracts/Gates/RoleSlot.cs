using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Gates;

/// <summary>
/// One required approver slot: any one of <see cref="AnyOf"/>. A quorum fills every slot with distinct people
/// (spec Section 8.4: for example High = CODEOWNER + (EM or TL); High feature adds PO).
/// </summary>
public sealed record RoleSlot(IReadOnlyList<ActorRole> AnyOf);
