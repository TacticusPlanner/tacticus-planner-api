using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;
using Xunit;

namespace TacticusPlanner.Persistence.IntegrationTests;

/// <summary>The Guild Raid settings are one jsonb document on the guild (<c>guild-raid-settings</c>).</summary>
public sealed class GuildRaidSettingsPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The stored names: an enum member renamed without a data migration fails here, not silently in a
    /// guild's settings.</summary>
    private const string StoredDocument = """
        {
          "revision": 4,
          "updatedAt": "2026-12-01T10:00:00+00:00",
          "updatedByPlayerId": "0193f1c2-0000-7000-8000-000000000001",
          "access": { "Officer": "Own", "Member": "None" },
          "firstPage": { "Leader": "overview", "CoLeader": "overview", "Officer": "damage", "Member": "loops" },
          "hiddenPages": { "Officer": ["tokens"], "Member": ["overview", "history"] },
          "teamMinimumPlayers": 5,
          "showNames": true,
          "filterBosses": [{ "bossId": "bossA", "difficulty": "Mythic" }],
          "filterEncounters": "Primes",
          "filterDamage": "Bomb",
          "filterKills": "Include",
          "tokens": { "mode": "PerDay", "perSeason": 30, "perDay": 3, "fullSpendAt": 40, "warnBelow": 35, "allowPersonalBands": false }
        }
        """;

    [Fact]
    public async Task TheStoredDocumentReadsBackByName()
    {
        await using var database = await PostgresTestDatabase.StartAsync(projects: 0);
        var guildId = await SeedGuildAsync(database);
        await using var db = database.CreateContext(profileId: null);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE guilds SET raid_settings = {StoredDocument}::jsonb WHERE id = {guildId.Value}", Ct);

        var settings = (await db.Guilds.AsNoTracking().SingleAsync(guild => guild.Id == guildId, Ct)).RaidSettings!;

        Assert.Equal(
            (4L, Guid.Parse("0193f1c2-0000-7000-8000-000000000001"), 5, true),
            (settings.Revision, settings.UpdatedByPlayerId!.Value, settings.TeamMinimumPlayers, settings.ShowNames));
        Assert.Equal(
            (GuildRaidAccessLevel.Own, GuildRaidAccessLevel.None, GuildRaidAccessLevel.WholeGuild),
            (settings.AccessOf(GuildRole.Officer), settings.AccessOf(GuildRole.Member), settings.AccessOf(GuildRole.CoLeader)));
        Assert.Equal(
            (GuildRaidPage.Overview, GuildRaidPage.Damage, GuildRaidPage.Loops),
            (settings.FirstPageOf(GuildRole.Leader), settings.FirstPageOf(GuildRole.Officer), settings.FirstPageOf(GuildRole.Member)));
        Assert.Equal([GuildRaidPage.Tokens], settings.HiddenPagesOf(GuildRole.Officer));
        Assert.Equal([GuildRaidPage.Overview, GuildRaidPage.History], settings.HiddenPagesOf(GuildRole.Member));
        Assert.Equal([new GuildRaidSettingsBossPick("bossA", GuildRaidDifficulty.Mythic)], settings.FilterBosses);
        Assert.Equal(
            (GuildRaidEncounterFilter.Primes, GuildRaidDamageFilter.Bomb, GuildRaidKillsFilter.Include),
            (settings.FilterEncounters, settings.FilterDamage, settings.FilterKills));
        Assert.Equal(
            new GuildRaidTokensSettings
            {
                Mode = GuildRaidTokensMode.PerDay,
                PerSeason = 30,
                PerDay = 3,
                FullSpendAt = 40,
                WarnBelow = 35,
                AllowPersonalBands = false,
            },
            settings.Tokens);
    }

    [Fact]
    public async Task ADocumentStoredBeforeTokensReadsTheDefaultTokens()
    {
        await using var database = await PostgresTestDatabase.StartAsync(projects: 0);
        var guildId = await SeedGuildAsync(database);
        await using var db = database.CreateContext(profileId: null);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE guilds SET raid_settings = {"""{ "revision": 2, "showNames": true }"""}::jsonb WHERE id = {guildId.Value}", Ct);

        var settings = (await db.Guilds.AsNoTracking().SingleAsync(guild => guild.Id == guildId, Ct)).RaidSettings!;

        Assert.Equal(GuildRaidTokensSettings.Default, settings.Tokens);
        Assert.Equal((GuildRaidTokensMode.Fixed, 28, 2, 26, 23, true),
            (settings.Tokens.Mode, settings.Tokens.PerSeason, settings.Tokens.PerDay, settings.Tokens.FullSpendAt,
                settings.Tokens.WarnBelow, settings.Tokens.AllowPersonalBands));
    }

    [Fact]
    public async Task SavedSettingsRoundTripAndAnAutomaticPickStaysNull()
    {
        await using var database = await PostgresTestDatabase.StartAsync(projects: 0);
        var picked = await SeedGuildAsync(database);
        var automatic = await SeedGuildAsync(database);
        var settings = new GuildRaidSettings
        {
            Revision = 1,
            Access = new Dictionary<GuildRole, GuildRaidAccessLevel> { [GuildRole.Member] = GuildRaidAccessLevel.Own },
            HiddenPages = new Dictionary<GuildRole, IReadOnlyList<GuildRaidPage>> { [GuildRole.Member] = [] },
            FilterBosses = [new GuildRaidSettingsBossPick("bossA", GuildRaidDifficulty.Legendary)],
            Tokens = new GuildRaidTokensSettings { Mode = GuildRaidTokensMode.PerDay, FullSpendAt = 24, WarnBelow = 20 },
        };
        await using (var db = database.CreateContext(profileId: null))
        {
            (await db.Guilds.SingleAsync(guild => guild.Id == picked, Ct)).RaidSettings = settings;
            (await db.Guilds.SingleAsync(guild => guild.Id == automatic, Ct)).RaidSettings = settings with { FilterBosses = null };
            await db.SaveChangesAsync(Ct);
        }

        await using (var db = database.CreateContext(profileId: null))
        {
            var stored = (await db.Guilds.AsNoTracking().SingleAsync(guild => guild.Id == picked, Ct)).RaidSettings!;
            Assert.Equal(settings.FilterBosses, stored.FilterBosses);
            Assert.Equal(settings.Tokens, stored.Tokens);
            Assert.Equal(GuildRaidAccessLevel.Own, stored.AccessOf(GuildRole.Member));
            Assert.Empty(stored.HiddenPagesOf(GuildRole.Member));
            Assert.Null((await db.Guilds.AsNoTracking().SingleAsync(guild => guild.Id == automatic, Ct)).RaidSettings!.FilterBosses);
        }
    }

    [Fact]
    public async Task AGuildWithNothingStoredReadsTheDefaults()
    {
        await using var database = await PostgresTestDatabase.StartAsync(projects: 0);
        var guildId = await SeedGuildAsync(database);
        await using var db = database.CreateContext(profileId: null);

        var guild = await db.Guilds.AsNoTracking().SingleAsync(entity => entity.Id == guildId, Ct);

        Assert.Null(guild.RaidSettings);
        Assert.Equal(
            (GuildRaidAccessLevel.WholeGuild, GuildRaidAccessLevel.OwnAndAggregates),
            (GuildRaidSettings.Default.AccessOf(GuildRole.Officer), GuildRaidSettings.Default.AccessOf(GuildRole.Member)));
        Assert.Equal([GuildRaidPage.Overview], GuildRaidSettings.Default.HiddenPagesOf(GuildRole.Member));
    }

    private static async Task<GuildId> SeedGuildAsync(PostgresTestDatabase database)
    {
        await using var db = database.CreateContext(profileId: null);
        var guild = new Guild
        {
            Id = GuildId.From(Guid.CreateVersion7()),
            TacticusGuildId = TacticusGuildId.From(Guid.NewGuid().ToString()),
            TacticusGuildIdHash = TacticusGuildIdHash.From([.. Guid.NewGuid().ToByteArray(), .. Guid.NewGuid().ToByteArray()]),
            Tag = $"S{Guid.NewGuid():N}"[..10],
            Name = "Settings",
        };
        db.Guilds.Add(guild);
        await db.SaveChangesAsync(Ct);
        return guild.Id;
    }
}
