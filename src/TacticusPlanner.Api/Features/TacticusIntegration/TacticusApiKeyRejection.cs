using System.Net;
using Refit;

namespace TacticusPlanner.Api.Features.TacticusIntegration;

/// <summary>
/// The Tacticus API refused a user's key (upstream 401 or 403): the key is unknown, was revoked or replaced in the
/// game, or lacks the scope the call needs. Tacticus answers 403 for all of these. The request to Planner was valid
/// and the upstream worked, so this is neither a 400 nor a 5xx: endpoints answer 422 with <see cref="IssueCode"/>,
/// so a client can tell the user to fix the key in the game.
/// </summary>
public static class TacticusApiKeyRejection
{
    public const string IssueCode = "tacticusApiKeyForbidden";

    public const int StatusCode = StatusCodes.Status422UnprocessableEntity;

    /// <summary>The OpenAPI description of the 422 an endpoint returns for a refused key.</summary>
    public const string ResponseDescription =
        "The Tacticus API refused the key: it was revoked or replaced, or lacks a scope this call needs (issueCode "
        + IssueCode + ").";

    public static bool IsKeyRejected(ApiException exception) =>
        exception.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
}
