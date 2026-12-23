using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>The player data that may stand for a guild member.</summary>
internal static class GuildMemberPlayerData
{
    /// <summary>
    /// Snapshots synced with the key their profile holds now: saving another key moves the success time past the
    /// snapshot. Reads every profile (<c>IgnoreQueryFilters</c>), because guild members are other profiles than the
    /// caller, so a caller must narrow it to the profiles it may read.
    /// </summary>
    public static IQueryable<PlayerDataSnapshot> SyncedWithCurrentKey(PlannerDbContext db) =>
        from snapshot in db.PlayerDataSnapshots.IgnoreQueryFilters().AsNoTracking()
        join integration in db.TacticusIntegrations.IgnoreQueryFilters().AsNoTracking()
            on snapshot.Id equals integration.Id
        where integration.TacticusSyncLastSucceededAt != null
            && snapshot.SyncedAt >= integration.TacticusSyncLastSucceededAt
        select snapshot;
}
