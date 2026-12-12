using TacticusPlanner.Api.Features.LegendaryEventPlans;
using TacticusPlanner.Domain.ShareLinks;

namespace TacticusPlanner.Api.Features.ShareLinks;

/// <summary>The caller's share link of one kind.</summary>
/// <param name="Kind">What the link shows.</param>
/// <param name="Token">The token the client puts in the link (22 base64url characters).</param>
/// <param name="CreatedAt">When this token was minted (UTC).</param>
public sealed record ShareLinkResponse(ShareLinkKind Kind, string Token, DateTimeOffset CreatedAt)
{
    public static ShareLinkResponse From(ShareLink link) => new(link.Kind, link.Token, link.CreatedAt);
}

/// <summary>A roster shared by link: the owner's live synced roster and nothing else.</summary>
/// <param name="PlayerName">The owner's in-game name from their last sync.</param>
/// <param name="SyncedAt">When the owner's player data last synced (UTC); equal to <c>Roster.TakenAt</c>.</param>
/// <param name="Roster">The owner's characters and MoWs.</param>
public sealed record SharedRosterResponse(string PlayerName, DateTimeOffset SyncedAt, RosterSnapshotResponse Roster);
