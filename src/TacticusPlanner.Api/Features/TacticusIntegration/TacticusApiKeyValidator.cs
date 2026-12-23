using System.Runtime.ExceptionServices;
using Refit;
using TacticusPlanner.Api.Features.Analytics;
using TacticusPlanner.TacticusApi;

namespace TacticusPlanner.Api.Features.TacticusIntegration;

public sealed class TacticusApiKeyValidator(ITacticusApi tacticusApi)
{
    public async Task<TacticusApiKeyValidationResult> ValidateAsync(
        string tacticusApiKey,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var response = await tacticusApi.GetPlayerAsync(tacticusApiKey, cancellationToken);
            var details = response.Player?.Details;

            return details is null || string.IsNullOrWhiteSpace(details.Name)
                ? Rejected(KeyRejectionReason.Refused)
                : new TacticusApiKeyValidationResult(new TacticusApiKeyPlayer(details.Name, details.PowerLevel));
        }
        catch (ApiException exception) when ((int)exception.StatusCode is 400 or 401 or 403 or 404)
        {
            return Rejected(TacticusApiKeyRejection.IsMissingScope(exception)
                ? KeyRejectionReason.MissingScope
                : KeyRejectionReason.Refused);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested
            && exception is ApiExceptionBase or HttpRequestException or TaskCanceledException)
        {
            return Rejected(KeyRejectionReason.UpstreamUnavailable, ExceptionDispatchInfo.Capture(exception));
        }

        // The format is only a reason for a failure, never a check of its own, so a key Tacticus accepts is always
        // saved, whatever it looks like.
        TacticusApiKeyValidationResult Rejected(KeyRejectionReason reason, ExceptionDispatchInfo? upstreamFailure = null) =>
            new(
                Player: null,
                Guid.TryParseExact(tacticusApiKey, "D", out _) ? reason : KeyRejectionReason.Malformed,
                upstreamFailure);
    }
}

/// <summary>
/// The player a valid key belongs to, or, when <see cref="Player"/> is null, why the key was rejected.
/// <see cref="UpstreamFailure"/> is set when Tacticus failed instead of answering: the caller rethrows it once it has
/// reported the reason, so the request still fails as an upstream error and not as a bad key.
/// </summary>
public sealed record TacticusApiKeyValidationResult(
    TacticusApiKeyPlayer? Player,
    KeyRejectionReason RejectionReason = KeyRejectionReason.None,
    ExceptionDispatchInfo? UpstreamFailure = null
);

public sealed record TacticusApiKeyPlayer(string Name, int PowerLevel);
