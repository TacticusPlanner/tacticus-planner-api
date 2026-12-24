using FastEndpoints;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;

namespace TacticusPlanner.Api.Features.ConnectedApps;

public sealed class GetConnectRequestRequest
{
    /// <summary>The query the app opened the approval page with, unchanged.</summary>
    [QueryParam]
    public string? Request { get; init; }
}

/// <param name="Id">The app's id.</param>
/// <param name="Name">The app's name.</param>
/// <param name="RedirectHost">Where the browser goes with the answer.</param>
public sealed record ConnectRequestResponse(string Id, string Name, string RedirectHost);

public sealed class GetConnectRequestEndpoint : Endpoint<GetConnectRequestRequest, ConnectRequestResponse>
{
    public override void Configure()
    {
        Get("connected-apps/request");
        this.RequireConnectedApps();
        Summary(summary =>
        {
            summary.Summary = "Reads which app asks to be connected.";
            summary.Response<ConnectRequestResponse>(StatusCodes.Status200OK, "What to ask the player.");
            summary.Response(StatusCodes.Status404NotFound, "Not a request of an app that may connect.");
        });
    }

    public override async Task HandleAsync(GetConnectRequestRequest req, CancellationToken ct)
    {
        if (ConnectRequest.Parse(req.Request) is not { } request)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        await Send.OkAsync(new ConnectRequestResponse(request.App.Id, request.App.Name, request.ReturnAddress.Host), ct);
    }
}

/// <param name="Request">The query the app opened the approval page with, unchanged.</param>
/// <param name="Approve">The player's answer.</param>
public sealed record AnswerConnectRequestRequest(string? Request, bool Approve);

/// <param name="RedirectUrl">The app's address to send the browser to. An approval in it works for two minutes.</param>
public sealed record AnswerConnectRequestResponse(string RedirectUrl);

public sealed class AnswerConnectRequestEndpoint(ConnectCodes codes)
    : Endpoint<AnswerConnectRequestRequest, AnswerConnectRequestResponse>
{
    public override void Configure()
    {
        Post("connected-apps/request");
        this.RequireConnectedApps();
        Summary(summary =>
        {
            summary.Summary = "Lets an app connect to the caller's planner data, or declines.";
            summary.Response<AnswerConnectRequestResponse>(StatusCodes.Status200OK, "Where to send the browser.");
            summary.Response(
                StatusCodes.Status404NotFound,
                "Not a request of an app that may connect, or the caller has no planner account yet.");
        });
    }

    public override async Task HandleAsync(AnswerConnectRequestRequest req, CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId
            || ConnectRequest.Parse(req.Request) is not { } request)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        await Send.OkAsync(
            new AnswerConnectRequestResponse(req.Approve
                ? request.AnswerWith("code", codes.Issue(request, profileId))
                : request.AnswerWith("error", "access_denied")),
            ct);
    }
}
