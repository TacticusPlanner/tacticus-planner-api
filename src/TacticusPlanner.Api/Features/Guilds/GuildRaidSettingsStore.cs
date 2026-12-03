using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

/// <summary>
/// Writes <see cref="Guild.RaidSettings"/> with a compare-and-swap on the stored document, never through the guild
/// row's revision: a roster sync, which saves the guild, cannot fail a settings save, and a settings save cannot fail
/// a sync.
/// </summary>
internal static class GuildRaidSettingsStore
{
    private const int Attempts = 3;

    /// <summary>Reads the stored document, applies <paramref name="change"/> and writes the result only while the
    /// document is still the one read. Another write in between starts over, so <paramref name="change"/> sees it.</summary>
    /// <param name="change">The new document, or <see langword="null"/> to refuse the change (such as a stale
    /// revision).</param>
    /// <returns>The stored document, or <see langword="null"/> when <paramref name="change"/> refused or other writes
    /// kept winning.</returns>
    public static async Task<GuildRaidSettings?> UpdateAsync(
        PlannerDbContext db, GuildId guildId, Func<GuildRaidSettings, GuildRaidSettings?> change, CancellationToken ct)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var stored = await db.Guilds.AsNoTracking()
                .Where(guild => guild.Id == guildId)
                .Select(guild => guild.RaidSettings)
                .SingleAsync(ct);
            if (change(stored ?? GuildRaidSettings.Default) is not { } next)
            {
                return null;
            }

            var written = await db.Guilds
                .Where(guild => guild.Id == guildId && guild.RaidSettings == stored)
                .ExecuteUpdateAsync(setters => setters.SetProperty(guild => guild.RaidSettings, next), ct);
            if (written == 1)
            {
                return next;
            }
        }

        return null;
    }
}
