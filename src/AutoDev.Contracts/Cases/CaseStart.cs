using System.Text.Json.Serialization;
using AutoDev.Contracts.Model;

namespace AutoDev.Contracts.Cases;

/// <summary>
/// The <c>CaseWorkflow</c> run input (spec Section 4.2): <c>CaseStart{tenant, caseId, channelRef, inboxRef, requesterOid}</c>.
/// After continue-as-new it also carries the <see cref="Snapshot"/>; the <c>[WorkflowInit]</c> constructor builds state from it.
/// </summary>
/// <param name="ReopenOf">The closed case this one reopens (<c>@AutoDev reopen</c>).</param>
/// <param name="Synthetic">A synthetic probe case: stops after triage, skips Jira, books cost to team <c>probe</c>.</param>
public sealed record CaseStart(
    string Tenant,
    string CaseId,
    ChannelRef Channel,
    InboxRef InboxRef,
    string RequesterOid,
    DateTimeOffset ReceivedAt,
    string? ReopenOf = null,
    bool Synthetic = false,
    CaseSnapshot? Snapshot = null,
    int SchemaVersion = 1)
{
    /// <summary>The thread key (unique in <c>case_threads</c>).</summary>
    [JsonIgnore]
    public string ThreadKey => Channel.ThreadKey();

    /// <summary>The workflow ID <c>case/{caseId}</c>.</summary>
    [JsonIgnore]
    public string WorkflowId => WorkflowIds.Case(CaseId);

    /// <summary>The platform of the case thread.</summary>
    [JsonIgnore]
    public ChatPlatform Platform => Channel.Platform;
}
