using AutoDev.Activities.GitHubWriter.Changesets;
using AutoDev.Contracts;
using Octokit;
using Temporalio.Exceptions;

namespace AutoDev.Activities.GitHubWriter;

/// <summary>
/// Maps GitHub failures to the Section 10.6 error types: 401 and plain 403 are <c>GitHubAuth</c>, 404 is
/// <c>GitHubNotFound</c>, 422 is <c>GitHubUnprocessable</c> (callers handle "already exists" first), a changeset that does
/// not apply is <c>HeadMismatch</c>; primary rate limits honor the reset time and secondary limits wait at least 60 s.
/// 5xx and network errors stay retryable.
/// </summary>
public static class GitHubErrors
{
    /// <summary>The minimum wait on a secondary rate limit.</summary>
    public static readonly TimeSpan SecondaryLimitWait = TimeSpan.FromSeconds(60);

    /// <summary>The Temporal failure for <paramref name="exception"/>, or the exception itself when it should retry as is.</summary>
    public static Exception Map(Exception exception) => exception switch
    {
        ApplicationFailureException => exception,
        ChangesetException => ActivityFailures.NonRetryable(ErrorTypes.HeadMismatch),
        AuthorizationException => ActivityFailures.NonRetryable(ErrorTypes.GitHubAuth),
        SecondaryRateLimitExceededException secondary => ActivityFailures.Retryable(ErrorTypes.RateLimited, Max(RetryAfter(secondary), SecondaryLimitWait)),
        RateLimitExceededException primary => ActivityFailures.Retryable(ErrorTypes.RateLimited, Max(primary.GetRetryAfterTimeSpan(), TimeSpan.FromSeconds(1))),
        ForbiddenException => ActivityFailures.NonRetryable(ErrorTypes.GitHubAuth),
        NotFoundException => ActivityFailures.NonRetryable(ErrorTypes.GitHubNotFound),
        ApiValidationException => ActivityFailures.NonRetryable(ErrorTypes.GitHubUnprocessable),
        _ => exception,
    };

    private static TimeSpan RetryAfter(ApiException exception) =>
        exception.HttpResponse?.Headers is { } headers && headers.TryGetValue("Retry-After", out string? value) && int.TryParse(value, out int seconds)
            ? TimeSpan.FromSeconds(seconds)
            : TimeSpan.Zero;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
