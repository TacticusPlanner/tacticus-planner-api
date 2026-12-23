namespace TacticusPlanner.Api.Http;

/// <summary>An upstream service failed, timed out or could not be reached, and the endpoint has no answer without it.
/// <see cref="GlobalExceptionHandler"/> answers 503 <c>upstreamUnavailable</c>.</summary>
public sealed class UpstreamUnavailableException(Exception innerException)
    : Exception("An upstream service is unavailable.", innerException);
