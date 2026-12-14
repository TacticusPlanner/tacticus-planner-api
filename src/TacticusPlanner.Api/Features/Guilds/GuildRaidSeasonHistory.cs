using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>Which past seasons a guild can load (spec: guild-raid-season-history, "The listing stops where Tacticus
/// stops").</summary>
public static class GuildRaidSeasonHistory
{
    /// <summary>How many seasons below the newest stored one are loadable: with the newest, the 12 Tokens shows.</summary>
    public const int Window = 11;

    /// <summary>How many stored seasons loading the history aims for: the 12 Tokens shows.</summary>
    public const int Kept = Window + 1;

    /// <param name="stored">Every season number the guild stored.</param>
    /// <param name="served">The seasons Tacticus last said it serves for the guild; null when none was recorded.</param>
    /// <param name="floor">No season at or below it is loadable; null when none was found.</param>
    /// <returns>The loadable season numbers, newest first.</returns>
    public static IReadOnlyList<int> Loadable(IReadOnlyCollection<int> stored, IReadOnlyCollection<int>? served, int? floor)
    {
        if (stored.Count == 0)
        {
            return [];
        }

        // Tacticus's list names only some of what it serves (the current and the previous season, seen live), so it
        // adds to the window rather than replacing it; the floor marks where the history really ends.
        var newest = stored.Max();
        var listed = (served ?? []).Where(season => season < newest);
        return [.. Enumerable.Range(newest - Window, Window).Concat(listed)
            .Where(season => season > 0 && season > (floor ?? 0) && !stored.Contains(season))
            .Distinct()
            .OrderDescending()];
    }

    /// <summary>The guild's loadable seasons, newest first, from what it stored, its recorded list and its floor.</summary>
    public static async Task<IReadOnlyList<int>> LoadableAsync(PlannerDbContext db, Guild guild, CancellationToken ct)
    {
        var stored = await db.GuildRaidSeasons.AsNoTracking()
            .Where(season => season.GuildId == guild.Id)
            .Select(season => season.SeasonNumber)
            .ToListAsync(ct);
        return await LoadableAsync(db, guild, stored, ct);
    }

    private static async Task<IReadOnlyList<int>> LoadableAsync(
        PlannerDbContext db, Guild guild, IReadOnlyCollection<int> stored, CancellationToken ct)
    {
        var floor = await db.GuildRaidSyncStates.AsNoTracking()
            .Where(state => state.GuildId == guild.Id)
            .Select(state => state.HistoryFloor)
            .SingleOrDefaultAsync(ct);
        return Loadable(stored, guild.RaidSeasonsServed, floor);
    }

    /// <summary>Every stored season of the guild and every loadable one, newest first (spec: guild-raid-performance,
    /// "Seasons are read from what the guild stored").</summary>
    public static async Task<IReadOnlyList<GuildRaidSeasonRef>> ListAsync(
        PlannerDbContext db, Guild guild, GuildRaidSeasonCalendar? calendar, CancellationToken ct)
    {
        var stored = await db.GuildRaidSeasons.AsNoTracking()
            .Where(season => season.GuildId == guild.Id)
            .Select(season => new { season.SeasonNumber, Final = season.FinalizedAt != null, season.Detail })
            .ToListAsync(ct);
        var loadable = await LoadableAsync(db, guild, [.. stored.Select(season => season.SeasonNumber)], ct);
        return [.. stored
            .Select(season => GuildRaidSeasonRef.Of(season.SeasonNumber, season.Final, season.Detail, calendar))
            .Concat(loadable.Select(season => GuildRaidSeasonRef.Of(season, true, GuildRaidSeasonDetail.NotLoaded, calendar)))
            .OrderByDescending(season => season.Season)];
    }
}
