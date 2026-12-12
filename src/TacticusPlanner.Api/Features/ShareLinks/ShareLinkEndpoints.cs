using FastEndpoints;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.ShareLinks;

namespace TacticusPlanner.Api.Features.ShareLinks;

internal static class ShareLinkRoutes
{
    public const string OwnerRoute = "me/share-links/{kind}";

    public const string KindDescription = "The only kind is roster.";

    /// <summary>The route's kind, or null when it is unknown (answered as 404).</summary>
    public static ShareLinkKind? Kind(IEndpoint endpoint) =>
        ShareLinkKinds.FromSegment(endpoint.HttpContext.GetRouteValue("kind")?.ToString());
}

public sealed class GetShareLinkEndpoint : EndpointWithoutRequest<ShareLinkResponse>
{
    public override void Configure()
    {
        Get(ShareLinkRoutes.OwnerRoute);
        Summary(summary =>
        {
            summary.Summary = "Reads the caller's share link of one kind.";
            summary.Description = ShareLinkRoutes.KindDescription;
            summary.Response<ShareLinkResponse>(StatusCodes.Status200OK);
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status404NotFound, "The caller has no link of this kind, no profile, or the kind is unknown.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is null || ShareLinkRoutes.Kind(this) is not { } kind)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        var link = await Resolve<ShareLinkService>().GetAsync(kind, ct);
        if (link is null)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        await Send.OkAsync(ShareLinkResponse.From(link), ct);
    }
}

public sealed class ReplaceShareLinkEndpoint : EndpointWithoutRequest<ShareLinkResponse>
{
    public override void Configure()
    {
        Post(ShareLinkRoutes.OwnerRoute);
        Summary(summary =>
        {
            summary.Summary = "Makes a new share link of one kind, replacing the caller's old one.";
            summary.Description = ShareLinkRoutes.KindDescription + " The old link's token stops working at once. "
                + "A roster link needs synced player data (409 playerDataNotSynced).";
            summary.Response<ShareLinkResponse>(StatusCodes.Status200OK, "The new link.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status404NotFound, "The caller has no profile, or the kind is unknown.");
            summary.Response(StatusCodes.Status409Conflict, "playerDataNotSynced: a roster link needs synced player data.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is not { } profileId || ShareLinkRoutes.Kind(this) is not { } kind)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        switch (await Resolve<ShareLinkService>().ReplaceAsync(profileId, kind, ct))
        {
            case ReplaceShareLinkResult.Replaced replaced:
                await Send.OkAsync(ShareLinkResponse.From(replaced.Link), ct);
                return;
            default:
                await this.SendConflictAsync(
                    "playerDataNotSynced", "Sync your player data before sharing your roster.", current: null, ct);
                return;
        }
    }
}

public sealed class DeleteShareLinkEndpoint : EndpointWithoutRequest
{
    public override void Configure()
    {
        Delete(ShareLinkRoutes.OwnerRoute);
        Summary(summary =>
        {
            summary.Summary = "Turns off the caller's share link of one kind.";
            summary.Description = ShareLinkRoutes.KindDescription + " Its token stops working at once. Idempotent.";
            summary.Response(StatusCodes.Status204NoContent, "The link is gone (or there was none).");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status404NotFound, "The caller has no profile, or the kind is unknown.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        if (ProcessorState<CurrentUserState>().ProfileId is null || ShareLinkRoutes.Kind(this) is not { } kind)
        {
            await this.SendNotFoundProblemAsync(ct);
            return;
        }

        await Resolve<ShareLinkService>().DeleteAsync(kind, ct);
        await Send.NoContentAsync(ct);
    }
}
