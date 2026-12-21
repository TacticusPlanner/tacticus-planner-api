using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Persistence.Configurations;

namespace TacticusPlanner.Persistence;

/// <summary>
/// Writes <see cref="Guild.RaidSettings"/> with a compare-and-swap on the stored document, never through the guild
/// row's revision: a roster sync, which saves the guild, cannot fail a settings save, and a settings save cannot fail
/// a sync.
/// </summary>
public static class GuildRaidSettingsStore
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
        var (table, id, settings) = Names(db);
        var select = $"SELECT {settings}::text AS \"Value\" FROM {table} WHERE {id} = {{0}}";
        var update = $"UPDATE {table} SET {settings} = {{0}}::jsonb WHERE {id} = {{1}} AND {settings} IS NOT DISTINCT FROM {{2}}::jsonb";
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            // The document as stored, compared as stored: one saved before a field existed reads with that field's
            // default, so re-serialising what was read would never match it again.
            var stored = await db.Database
                .SqlQueryRaw<string?>(select, guildId.Value)
                .SingleAsync(ct);
            var read = stored is null
                ? GuildRaidSettings.Default
                : JsonSerializer.Deserialize<GuildRaidSettings>(stored, RaidSettingsJson.Options) ?? GuildRaidSettings.Default;
            if (change(read) is not { } next)
            {
                return null;
            }

            var written = await db.Database.ExecuteSqlRawAsync(
                update,
                [
                    new NpgsqlParameter { Value = RaidSettingsJson.Serialize(next), NpgsqlDbType = NpgsqlDbType.Text },
                    guildId.Value,
                    new NpgsqlParameter { Value = (object?)stored ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text },
                ],
                ct);
            if (written == 1)
            {
                return next;
            }
        }

        return null;
    }

    /// <summary>The guilds table and its two columns as the model maps them, quoted for SQL.</summary>
    private static (string Table, string Id, string Settings) Names(PlannerDbContext db)
    {
        var sql = db.GetService<ISqlGenerationHelper>();
        var guild = db.Model.FindEntityType(typeof(Guild))!;
        return (
            sql.DelimitIdentifier(guild.GetTableName()!, guild.GetSchema()),
            sql.DelimitIdentifier(guild.FindProperty(nameof(Guild.Id))!.GetColumnName()),
            sql.DelimitIdentifier(guild.FindProperty(nameof(Guild.RaidSettings))!.GetColumnName()));
    }
}
