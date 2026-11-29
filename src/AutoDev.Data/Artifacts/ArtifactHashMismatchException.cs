using AutoDev.Contracts;

namespace AutoDev.Data.Artifacts;

/// <summary>Stored bytes do not match the content address: non-retryable <c>HashMismatch</c> (spec Section 10.6).</summary>
public sealed class ArtifactHashMismatchException(string artifactId) : Exception($"Artifact {artifactId} failed its sha256 check")
{
    /// <summary>The Temporal error type the activity throws.</summary>
    public string ErrorType => ErrorTypes.HashMismatch;
}
