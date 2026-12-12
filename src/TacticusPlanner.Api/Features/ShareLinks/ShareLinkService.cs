using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Domain.ShareLinks;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.ShareLinks;

public abstract record ReplaceShareLinkResult
{
    public sealed record Replaced(ShareLink Link) : ReplaceShareLinkResult;

    /// <summary>A roster link was asked for before the profile's player data ever synced.</summary>
    public sealed record PlayerDataNotSynced : ReplaceShareLinkResult;
}

/// <summary>
/// Owns share links of every kind (<c>share-links</c>): the owner's read, replace and delete (scoped to the caller by
/// the profile query filter), and the public token lookup that every kind's read endpoint starts from.
/// </summary>
public sealed class ShareLinkService(PlannerDbContext db, TimeProvider time)
{
    public Task<ShareLink?> GetAsync(ShareLinkKind kind, CancellationToken ct) =>
        db.ShareLinks.AsNoTracking().FirstOrDefaultAsync(entity => entity.Kind == kind, ct);

    /// <summary>Mints a new token for the caller's link of <paramref name="kind"/>, creating the link when there is
    /// none. The old token stops resolving when this commits. Runs under the profile lock so concurrent calls
    /// cannot both insert.</summary>
    public async Task<ReplaceShareLinkResult> ReplaceAsync(ProfileId profileId, ShareLinkKind kind, CancellationToken ct)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async Task<ReplaceShareLinkResult> () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.LockCurrentProfileAsync(ct);
            if (!await MeetsPreconditionAsync(profileId, kind, ct))
                return new ReplaceShareLinkResult.PlayerDataNotSynced();

            var token = ShareLinkTokens.Mint();
            var link = await db.ShareLinks.FirstOrDefaultAsync(entity => entity.Kind == kind, ct);
            if (link is null)
            {
                link = new ShareLink { Id = ShareLinkId.From(Guid.CreateVersion7()), ProfileId = profileId, Kind = kind };
                db.ShareLinks.Add(link);
            }
            else
            {
                // A new token is a new link to whoever holds the old one, so it is dated now.
                link.CreatedAt = time.GetUtcNow();
            }

            link.Token = token;
            link.TokenHash = ShareLinkTokens.Hash(token);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new ReplaceShareLinkResult.Replaced(link);
        });
    }

    /// <summary>Removes the caller's link of <paramref name="kind"/>, if any.</summary>
    public Task DeleteAsync(ShareLinkKind kind, CancellationToken ct) =>
        db.ShareLinks.Where(entity => entity.Kind == kind).ExecuteDeleteAsync(ct);

    /// <summary>The profile that owns the link of <paramref name="kind"/> with <paramref name="token"/>, or null for a
    /// malformed token or one of no such link. Works without a signed-in caller.</summary>
    public async Task<ProfileId?> ResolveAsync(string? token, ShareLinkKind kind, CancellationToken ct)
    {
        if (!ShareLinkTokens.IsWellFormed(token))
            return null;

        var hash = ShareLinkTokens.Hash(token!);
        // IgnoreQueryFilters: the reader is anonymous, or another profile than the owner.
        var profileId = await db.ShareLinks.IgnoreQueryFilters().AsNoTracking()
            .Where(entity => entity.TokenHash == hash && entity.Kind == kind)
            .Select(entity => (ProfileId?)entity.ProfileId)
            .FirstOrDefaultAsync(ct);
        return profileId;
    }

    private Task<bool> MeetsPreconditionAsync(ProfileId profileId, ShareLinkKind kind, CancellationToken ct) => kind switch
    {
        ShareLinkKind.Roster => db.PlayerDataSnapshots.AnyAsync(entity => entity.Id == profileId, ct),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown share link kind."),
    };
}
