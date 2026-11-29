using System.Security.Cryptography;
using System.Text;
using AutoDev.Contracts;
using AutoDev.Contracts.Activities;
using AutoDev.Contracts.Cases;
using AutoDev.Contracts.Model;

namespace AutoDev.Workflows.Tests.Support;

/// <summary>Clearly fake reference data shaped like spec Section 12.1 (S1).</summary>
public static class TestData
{
    public const string Tenant = "ssi-core";
    public const string Requester = "oid-requester-okafor";
    public const string Owner = "oid-owner-alvarez";
    public const string Approver = "oid-approver-chen";
    public const string ProductOwner = "oid-po-gupta";
    public const string EngineeringManager = "oid-em-kim";
    /// <summary>A CODEOWNER of the scope who is not in the approvers group (Reassign may add them).</summary>
    public const string BackupCodeowner = "oid-codeowner-backup";
    public const string PlatformOwner = "oid-apo-lindqvist";
    public const string Security = "oid-sec-haddad";
    public const string Operator = "oid-ops-osei";
    public static readonly RepoId Repo = new("ssi", "timekeeping-api");
    public static readonly ChannelRef Channel = new(ChatPlatform.Slack, "T024BE7LD", "C07TKBUGS", "1793715525.001200");
    public static readonly IReadOnlyList<string> Scope = ["src/Timekeeping.Domain/Shifts/ShiftWindow.cs", "tests/Timekeeping.Tests/ShiftWindowTests.cs"];

    public static ArtifactRef Ref(string type, string id) => new($"art_{id}", Sha(id), type);

    public static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static InboxRef Inbox(string id, DateTimeOffset at) => new($"slack:T024BE7LD:{id}", "slack", $"restricted/inbox/{id}", Sha(id), at);

    public static CaseStart Start(string caseId, DateTimeOffset at, bool synthetic = false) =>
        new(Tenant, caseId, Channel, Inbox("Ev0001", at), Requester, at, Synthetic: synthetic);

    public static InboundMessage Message(CaseStart start, InboxRef inbox, InboundMessageKind kind, DateTimeOffset at) =>
        new(start.CaseId, start.ThreadKey, inbox, kind, at, start.RequesterOid);

    public static RoutingDecision Routing(AutonomyLevel autonomy = AutonomyLevel.L2, bool securitySensitive = false, bool inScope = true) => new()
    {
        Ref = Ref("policy.routing", "routing"),
        InScope = inScope,
        Autonomy = autonomy,
        PolicyVersion = "policy@2026.11.1",
        PolicyDecisionId = "pd-1",
        OutOfScopeReason = inScope ? null : "repo_not_allowlisted",
        Repo = Repo,
        BaseBranch = "main",
        Component = "timekeeping-api",
        Lobs = ["ALPHA"],
        Team = "timekeeping-core",
        CaseOwnerOid = Owner,
        TriageOwnerOid = Owner,
        JiraProject = "TK",
        SecuritySensitive = securitySensitive,
        AppSecChannel = new ChannelRef(ChatPlatform.Slack, "T024BE7LD", "C0APPSEC", "root"),
        ShadowChannel = new ChannelRef(ChatPlatform.Slack, "T024BE7LD", "C0SHADOW", "root"),
        ForkOwner = ForkOwner,
    };

    /// <summary>The bot organization the routing policy names (Section 8.6); deliberately not <c>{owner}-autodev</c>.</summary>
    public const string ForkOwner = "your-bots-autodev";

    public static RepoPin Pin(DateTimeOffset at, string sha = "7c1e9a4") => new(Repo, "main", sha, at, Ref("repo.pin", $"pin-{sha}"));
}
