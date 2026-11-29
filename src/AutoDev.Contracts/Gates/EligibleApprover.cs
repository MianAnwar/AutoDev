using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Gates;

/// <summary>An eligible approver in the gate snapshot: CODEOWNERS of the scoped paths intersected with the approver group.</summary>
public sealed record EligibleApprover(string EntraOid, IReadOnlyList<ActorRole> Roles);
