using FastEndpoints;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Features.Auth.Sessions;
using TacticusPlanner.Api.Http;

namespace TacticusPlanner.Api.Features.ConnectedApps;

public sealed class GetConnectRequestRequest
{
    /// <summary>The <c>request</c> value the approval page was opened with.</summary>
    [QueryParam]
    public string? Request { get; init; }
}

/// <param name="Id">The app's id.</param>
/// <param name="Name">The app's name.</param>
/// <param name="RedirectHost">Where the browser goes with the answer.</param>
public sealed record ConnectRequestResponse(string Id, string Name, string RedirectHost);

public sealed class GetConnectRequestEndpoint(ConnectRequests requests)
    : Endpoint<GetConnectRequestRequest, ConnectRequestResponse>
{
    public override void Configure()
    {
        Get("connected-apps/request");
        this.RequireConnectedApps();
        Summary(summary =>
        {
            summary.Summary = "Reads which app asks to be connected.";
            summary.Response<ConnectRequestResponse>(StatusCodes.Status200OK, "What to ask the player.");
            summary.Response(StatusCodes.Status404NotFound, "The request is unknown or older than an hour: start again in the app.");
        });
    }

    public override async Task HandleAsync(GetConnectRequestRequest req, CancellationToken ct)
    {
        if (requests.OpenRequest(req.Request) is not { } request)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        await Send.OkAsync(
            new ConnectRequestResponse(request.App.Id, request.App.Name, new Uri(request.RedirectUri).Host), ct);
    }
}

/// <param name="Request">The <c>request</c> value the approval page was opened with.</param>
/// <param name="Approve">The player's answer.</param>
public sealed record AnswerConnectRequestRequest(string? Request, bool Approve);

/// <param name="RedirectUrl">Where to send the browser next; it ends at the app. Works for two minutes.</param>
public sealed record AnswerConnectRequestResponse(string RedirectUrl);

public sealed class AnswerConnectRequestEndpoint(ConnectRequests requests, IOptions<SignInOptions> signIn)
    : Endpoint<AnswerConnectRequestRequest, AnswerConnectRequestResponse>
{
    public override void Configure()
    {
        Post("connected-apps/request");
        this.RequireConnectedApps();
        Summary(summary =>
        {
            summary.Summary = "Connects an app to the caller's planner data, or declines.";
            summary.Response<AnswerConnectRequestResponse>(StatusCodes.Status200OK, "Where to send the browser.");
            summary.Response(
                StatusCodes.Status404NotFound,
                "The request is unknown or older than an hour, or the caller has no planner account yet.");
        });
    }

    public override async Task HandleAsync(AnswerConnectRequestRequest req, CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId
            || requests.OpenRequest(req.Request) is not { } request)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        await Send.OkAsync(
            new AnswerConnectRequestResponse(QueryHelpers.AddQueryString(
                signIn.Value.ApiAddress(ConnectedAppsFeature.AuthorizePath) + request.Query,
                ConnectRequests.ApprovalParameter,
                requests.SealAnswer(request.Query, profileId, req.Approve))),
            ct);
    }
}
