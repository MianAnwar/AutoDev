using AutoDev.Observability;
using Microsoft.Extensions.Logging;

namespace AutoDev.Activities.GitHubWriter;

/// <summary>Source-generated log events of the Writer (range 3000s, spec Section 7.3). Structured fields only, never text.</summary>
internal static partial class GitHubWriterLog
{
    [LoggerMessage(EventId = LogEvents.GitHub.PrOpened, EventName = LogEventNames.GitHubPrOpened, Level = LogLevel.Information,
        Message = "Draft PR {PrNumber} opened for case {CaseId} (existing: {AlreadyExisted})")]
    public static partial void PrOpened(this ILogger logger, string caseId, int prNumber, bool alreadyExisted);

    [LoggerMessage(EventId = LogEvents.GitHub.CiRerunRequested, EventName = LogEventNames.CiRerunRequested, Level = LogLevel.Information,
        Message = "CI re-run requested from the case owner for case {CaseId}, run {RunId}")]
    public static partial void CiRerunRequested(this ILogger logger, string caseId, long runId);

    [LoggerMessage(EventId = 3002, EventName = "github.head_mismatch", Level = LogLevel.Warning,
        Message = "Head mismatch on {Branch} for case {CaseId}: {ReasonCode}")]
    public static partial void HeadMismatch(this ILogger logger, string caseId, string branch, string reasonCode);

    [LoggerMessage(EventId = 3003, EventName = "github.commit.created", Level = LogLevel.Information,
        Message = "Commit {CommitSha} on {Branch} for case {CaseId} (existing: {AlreadyExisted})")]
    public static partial void CommitCreated(this ILogger logger, string caseId, string branch, string commitSha, bool alreadyExisted);

    [LoggerMessage(EventId = 3004, EventName = "github.reviewers.fallback", Level = LogLevel.Information,
        Message = "Reviewer request for PR {PrNumber} fell back to {Fallback}")]
    public static partial void ReviewerFallback(this ILogger logger, int prNumber, string fallback);
}
