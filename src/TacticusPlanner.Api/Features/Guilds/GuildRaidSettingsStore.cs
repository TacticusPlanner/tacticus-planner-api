using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence;
using TacticusPlanner.Persistence.Configurations;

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
            // The document as stored, compared as stored: one saved before a field existed reads with that field's
            // default, so re-serialising what was read would never match it again.
            var stored = await db.Database
                .SqlQuery<string?>($"SELECT raid_settings::text AS \"Value\" FROM guilds WHERE id = {guildId.Value}")
                .SingleAsync(ct);
            var read = stored is null
                ? GuildRaidSettings.Default
                : JsonSerializer.Deserialize<GuildRaidSettings>(stored, RaidSettingsJson.Options) ?? GuildRaidSettings.Default;
            if (change(read) is not { } next)
            {
                return null;
            }

            var written = await db.Database.ExecuteSqlAsync(
                $"""
                UPDATE guilds SET raid_settings = {RaidSettingsJson.Serialize(next)}::jsonb
                WHERE id = {guildId.Value} AND raid_settings IS NOT DISTINCT FROM {stored}::jsonb
                """,
                ct);
            if (written == 1)
            {
                return next;
            }
        }

        return null;
    }
}
