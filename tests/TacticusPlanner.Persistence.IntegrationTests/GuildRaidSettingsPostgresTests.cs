using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using TacticusPlanner.Domain.Profiles;
using Xunit;

namespace TacticusPlanner.Persistence.IntegrationTests;

/// <summary>The Guild Raid settings and modifiers go with their guild, and outlive the player who saved last
/// (<c>guild-raid-settings</c>).</summary>
public sealed class GuildRaidSettingsPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SettingsRoundTripAndAPlayerDeleteForgetsWhoSavedLast()
    {
        await using var database = await PostgresTestDatabase.StartAsync(projects: 0);
        var (guildId, playerId) = await SeedGuildAsync(database);
        await using (var db = database.CreateContext(profileId: null))
        {
            db.GuildRaidSettings.Add(Settings(guildId, playerId, [new("bossA", GuildRaidDifficulty.Mythic)]));
            await db.SaveChangesAsync(Ct);
        }

        await using (var db = database.CreateContext(profileId: null))
        {
            var stored = await db.GuildRaidSettings.AsNoTracking().SingleAsync(entity => entity.GuildId == guildId, Ct);
            Assert.Equal([new GuildRaidSettingsBossPick("bossA", GuildRaidDifficulty.Mythic)], stored.FilterBosses);
            Assert.Equal((1L, playerId), (stored.Revision, stored.UpdatedByPlayerId));

            await db.GuildPlayers.Where(player => player.Id == playerId).ExecuteDeleteAsync(Ct);
            Assert.Null((await db.GuildRaidSettings.AsNoTracking().SingleAsync(entity => entity.GuildId == guildId, Ct))
                .UpdatedByPlayerId);
        }
    }

    [Fact]
    public async Task AutomaticBossesStayNullApartFromAList()
    {
        await using var database = await PostgresTestDatabase.StartAsync(projects: 0);
        var (guildId, playerId) = await SeedGuildAsync(database);
        await using (var db = database.CreateContext(profileId: null))
        {
            db.GuildRaidSettings.Add(Settings(guildId, playerId, null));
            await db.SaveChangesAsync(Ct);
        }

        await using (var db = database.CreateContext(profileId: null))
        {
            Assert.Null((await db.GuildRaidSettings.AsNoTracking().SingleAsync(entity => entity.GuildId == guildId, Ct))
                .FilterBosses);
        }
    }

    [Fact]
    public async Task GuildDeleteRemovesItsSettingsAndModifiers()
    {
        await using var database = await PostgresTestDatabase.StartAsync(projects: 0);
        var (guildId, playerId) = await SeedGuildAsync(database);
        await using (var db = database.CreateContext(profileId: null))
        {
            db.GuildRaidSettings.Add(Settings(guildId, playerId, null));
            db.GuildRaidModifiers.Add(new GuildRaidModifier
            {
                GuildId = guildId,
                SeasonNumber = 114,
                Difficulty = GuildRaidDifficulty.Legendary,
                Set = 2,
                EncounterIndex = 0,
                Text = "+50% crit damage",
            });
            await db.SaveChangesAsync(Ct);
        }

        await using (var db = database.CreateContext(profileId: null))
        {
            await db.Guilds.Where(guild => guild.Id == guildId).ExecuteDeleteAsync(Ct);
            Assert.False(await db.GuildRaidSettings.AnyAsync(entity => entity.GuildId == guildId, Ct));
            Assert.False(await db.GuildRaidModifiers.AnyAsync(entity => entity.GuildId == guildId, Ct));
        }
    }

    private static GuildRaidSettings Settings(
        GuildId guildId, GuildPlayerId playerId, IReadOnlyList<GuildRaidSettingsBossPick>? bosses) =>
        new()
        {
            GuildId = guildId,
            FirstPageLeaders = "Overview",
            FirstPageMembers = "Loops",
            FilterBosses = bosses,
            FilterEncounters = "All",
            FilterDamage = "Battle",
            FilterKills = "Exclude",
            UpdatedByPlayerId = playerId,
        };

    private static async Task<(GuildId Guild, GuildPlayerId Player)> SeedGuildAsync(PostgresTestDatabase database)
    {
        await using var db = database.CreateContext(profileId: null);
        var guild = new Guild
        {
            Id = GuildId.From(Guid.CreateVersion7()),
            TacticusGuildId = TacticusGuildId.From(Guid.NewGuid().ToString()),
            TacticusGuildIdHash = TacticusGuildIdHash.From(Enumerable.Repeat((byte)7, 32).ToArray()),
            Tag = $"S{Guid.NewGuid():N}"[..10],
            Name = "Settings",
        };
        var player = new GuildPlayer
        {
            Id = GuildPlayerId.From(Guid.CreateVersion7()),
            GuildId = guild.Id,
            TacticusUserIdHash = TacticusUserIdHash.From(Enumerable.Repeat((byte)8, 32).ToArray()),
        };
        db.Guilds.Add(guild);
        db.GuildPlayers.Add(player);
        await db.SaveChangesAsync(Ct);
        return (guild.Id, player.Id);
    }
}
