using System.Net;
using TacticusPlanner.Api.Features.GuildWars;
using TacticusPlanner.Api.Features.LinkSync;
using TacticusPlanner.Domain.GuildWars;
using TacticusPlanner.GameDomain;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary><c>link-sync</c>, "A Guild War section syncs the live war": finding, adopting and starting the war, the
/// synced counts, attacks from the file and their upsert, and the guards.</summary>
public sealed class LinkSyncGuildWarTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private const string SyncUrl = "/api/v1/link/sync";
    private const string WarsUrl = "/api/v1/guild-wars";
    private const string CurrentUrl = "/api/v1/guild-wars/current";
    private const string AttacksUrl = "/api/v1/guild-wars/current/attacks";
    private const string Season = "guildWarSeasonC";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The war runs now: the API clamps file times to its clock and adopts only wars started around the game's war.
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    private static readonly DateTimeOffset StartsOn = Now.AddHours(-2);
    private static readonly DateTimeOffset EndsOn = Now.AddHours(30);
    private static readonly DateTimeOffset FileTime = Now.AddMinutes(-10);

    private async Task<HttpClient> ClientAsync() =>
        await GoalsTestHelpers.CreateProvisionedClientAsync(factory, $"link-gw-{Guid.NewGuid()}");

    private static LinkGuildWarEnemy Enemy(bool killed = true) => new(
        [
            new("ultraCalgar", (int)UnitProgression.EpicRedOneStar, (int)UnitRank.Gold1, 5000, killed),
            new("ultraTitus", (int)UnitProgression.EpicRedOneStar, (int)UnitRank.Gold1, 4000, killed),
        ],
        new("ultraDreadnought", (int)UnitProgression.EpicRedOneStar, null, null, null),
        [new("EnvArmourSupplies_Regional", 2), new("NotABuff", 1)],
        "LHE_Desert_03");

    private static LinkGuildWarAttack Win(
        string key = "slot:r2c1h0s3", int slot = 3, string zoneId = "Armoury", int row = 2, int column = 1,
        string[]? lineup = null, string[]? lost = null) =>
        new(key, "won", zoneId, row, column, slot, FileTime.AddHours(-1),
            lineup?.Select(id => new LinkGuildWarUnit(id, (int)UnitProgression.LegendaryRedFiveStars, (int)UnitRank.Diamond1)).ToList(),
            null, lineup is null ? null : lost ?? [], Enemy());

    private static LinkGuildWarSection Section(
        string hash = "g1",
        string gameWarId = "guild_war_20261211_0140",
        int tokensLeft = 7,
        string[]? used = null,
        IReadOnlyList<LinkGuildWarAttack>? attacks = null,
        string seasonId = Season,
        int level = 5,
        DateTimeOffset? startsOn = null,
        DateTimeOffset? endsOn = null) =>
        new(hash, gameWarId, seasonId, startsOn ?? StartsOn, endsOn ?? EndsOn, level, tokensLeft,
            used ?? ["ultraCalgar", "ultraTitus", "ultraApothecary"], attacks ?? [Win()]);

    private static LinkSyncRequest Request(LinkGuildWarSection section, DateTimeOffset? fileWrittenAt = null) =>
        new(1, "link", "0.1.0", fileWrittenAt ?? FileTime, new(null, null, null, section));

    private static async Task<LinkSyncResponse> SyncAsync(
        HttpClient client, LinkGuildWarSection section, DateTimeOffset? fileWrittenAt = null)
    {
        var response = await client.PostAsJsonAsync(SyncUrl, Request(section, fileWrittenAt), Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<LinkSyncResponse>(Ct))!;
    }

    private static async Task<GuildWarResponse?> CurrentAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<CurrentGuildWarResponse>(CurrentUrl, Ct))!.War;

    private static async Task<GuildWarResponse> OkWarAsync(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<GuildWarResponse>(Ct))!;
    }

    private static GuildWarLineupUnitDto Unit(string id) => new(id, UnitProgression.EpicRedOneStar, UnitRank.Gold1, 40, [30, 30]);

    [Fact]
    public async Task AFirstSyncStartsTheGamesWarWithItsCountsAndWins()
    {
        var client = await ClientAsync();

        var result = await SyncAsync(client, Section());

        Assert.Equal(new LinkSyncSectionResult("updated", 1, 0), result.Sections.GuildWar);
        var war = (await CurrentAsync(client))!;
        Assert.Equal((Season, 5, StartsOn), (war.SeasonId, war.BattlefieldLevel, war.StartedAt));
        Assert.Equal(3, war.TokensUsed);
        Assert.Equal(["ultraCalgar", "ultraTitus", "ultraApothecary"], war.DeployedUnitIds);
        Assert.NotNull(war.Sync);
        Assert.Equal(("guild_war_20261211_0140", 3, EndsOn), (war.Sync!.GameWarId, war.Sync.TokensUsed, war.Sync.EndsAt));

        var attack = Assert.Single(war.Attacks);
        Assert.Equal(("Armoury", 3, GuildWarAttackResult.Won, 2, 1, "link"),
            (attack.ZoneId, attack.Slot, attack.Result, attack.Row, attack.Column, attack.Source));
        Assert.Empty(attack.Characters);
        Assert.Null(attack.LostUnitIds);
        Assert.Equal("LHE_Desert_03", attack.Enemy!.BoardId);
        Assert.Equal([new GuildWarEnemyBuffDto("EnvArmourSupplies_Regional", 2)], attack.Enemy.Buffs);
        Assert.Equal(2, attack.Enemy.Characters.Count);
        Assert.All(attack.Enemy.Characters, unit =>
            Assert.Equal((GuildWarRarity.Epic, GuildWarEnemyUnitState.Killed, 0), (unit.Rarity!.Value, unit.State!.Value, unit.HealthLeft!.Value)));
        Assert.Equal("ultraDreadnought", attack.Enemy.Mow!.UnitId);
    }

    [Fact]
    public async Task TheSameFileTwiceIsUnchangedAndANewerOneUpdatesTheSameAttack()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section());

        var again = await SyncAsync(client, Section());
        Assert.Equal("unchanged", again.Sections.GuildWar!.Status);

        var later = await SyncAsync(client, Section(
            hash: "g2", tokensLeft: 5,
            attacks: [Win(lineup: ["ultraCalgar", "ultraTitus"], lost: ["ultraTitus"]), Win("slot:r0c0h1s0", 0, "Trenches1", 0, 0)]),
            FileTime.AddMinutes(30));

        Assert.Equal(new LinkSyncSectionResult("updated", 2, 0), later.Sections.GuildWar);
        var war = (await CurrentAsync(client))!;
        Assert.Equal(5, war.TokensUsed);
        Assert.Equal(2, war.Attacks.Count);
        var armoury = war.Attacks.Single(attack => attack.ZoneId == "Armoury");
        Assert.Equal(["ultraCalgar", "ultraTitus"], armoury.Characters.Select(unit => unit.UnitId));
        Assert.Equal(["ultraTitus"], armoury.LostUnitIds);
        Assert.Equal(UnitRank.Diamond1, armoury.Characters[0].Rank);
    }

    [Fact]
    public async Task AnOlderFileWritesNothing()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section());

        var older = await SyncAsync(client, Section(hash: "g0", tokensLeft: 9), FileTime.AddHours(-2));

        Assert.Equal("olderThanLastSync", older.Sections.GuildWar!.Status);
        Assert.Equal(3, (await CurrentAsync(client))!.TokensUsed);
    }

    [Fact]
    public async Task AHandLoggedWarFromTheSameWarIsAdoptedAndItsMatchingWinKept()
    {
        var client = await ClientAsync();
        await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 4, null), Ct));
        var logged = await OkWarAsync(await client.PostAsJsonAsync(AttacksUrl, new CreateGuildWarAttackRequest(
            "Armoury", 3, [Unit("ultraCalgar")], null, GuildWarAttackResult.Won, null, null, "mine", null, null, null,
            null), Ct));
        var manual = Assert.Single(logged.Attacks);

        await SyncAsync(client, Section(attacks: [Win(lineup: ["ultraCalgar"])]));

        var war = (await CurrentAsync(client))!;
        Assert.Equal(logged.Id, war.Id);
        Assert.Equal(5, war.BattlefieldLevel);
        var attack = Assert.Single(war.Attacks);
        Assert.Equal((manual.Id, "mine", "link", 2, 1), (attack.Id, attack.Notes, attack.Source, attack.Row, attack.Column));
        // The hand-logged lineup keeps the roster's levels.
        Assert.Equal(40, attack.Characters[0].XpLevel);
        Assert.NotNull(attack.Enemy);
    }

    private static async Task<GuildWarResponse> LogAsync(
        HttpClient client, string zoneId, string unitId, GuildWarAttackResult? result, GuildWarEnemyDto? enemy = null,
        int slot = 3) =>
        await OkWarAsync(await client.PostAsJsonAsync(AttacksUrl, new CreateGuildWarAttackRequest(
            zoneId, slot, [Unit(unitId)], null, result, null, enemy, null, null, null, null, null), Ct));

    private static UpdateGuildWarAttackRequest Edit(GuildWarAttackResponse attack, string? notes = null,
        IReadOnlyList<GuildWarLineupUnitDto>? characters = null) =>
        new(attack.ZoneId, attack.Slot, characters ?? attack.Characters, attack.Mow, attack.Result, attack.LostUnitIds,
            attack.Enemy, notes ?? attack.Notes, attack.Revision, attack.PreviousAttackId, attack.Row, attack.Column);

    [Fact]
    public async Task AHandLoggedLineupStaysAsItIsOnEveryLaterSync()
    {
        var client = await ClientAsync();
        await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, null), Ct));
        await LogAsync(client, "Armoury", "ultraCalgar", GuildWarAttackResult.Won);

        await SyncAsync(client, Section(attacks: [Win(lineup: ["ultraCalgar"])]));
        await SyncAsync(client, Section(hash: "g2", attacks: [Win(lineup: ["ultraCalgar", "ultraTitus"], lost: ["ultraTitus"])]),
            FileTime.AddMinutes(30));

        var attack = Assert.Single((await CurrentAsync(client))!.Attacks);
        Assert.Equal(["ultraCalgar"], attack.Characters.Select(unit => unit.UnitId));
        Assert.Equal(40, attack.Characters[0].XpLevel);
        Assert.Null(attack.LostUnitIds);
    }

    [Fact]
    public async Task ALineupThePlayerSavesOnASyncedAttackStaysAsItIs()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section(attacks: [Win(lineup: ["ultraCalgar"])]));
        var war = (await CurrentAsync(client))!;
        var synced = Assert.Single(war.Attacks);
        Assert.Equal(0, synced.Characters[0].XpLevel);

        await OkWarAsync(await client.PutAsJsonAsync($"{WarsUrl}/{war.Id}/attacks/{synced.Id}",
            Edit(synced, characters: [Unit("ultraCalgar")]), Ct));
        await SyncAsync(client, Section(hash: "g2", attacks: [Win(lineup: ["ultraCalgar", "ultraTitus"])]),
            FileTime.AddMinutes(30));

        var attack = Assert.Single((await CurrentAsync(client))!.Attacks);
        Assert.Equal(["ultraCalgar"], attack.Characters.Select(unit => unit.UnitId));
        Assert.Equal(40, attack.Characters[0].XpLevel);
    }

    [Fact]
    public async Task AHandLoggedAttackIsMatchedByItsUnitsBeforeAnyAttackOnTheSameSlot()
    {
        var client = await ClientAsync();
        await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, null), Ct));
        var manual = Assert.Single((await LogAsync(client, "Armoury", "ultraTitus", GuildWarAttackResult.Won)).Attacks);

        await SyncAsync(client, Section(attacks:
        [
            Win("slot:armoury:0:3", lineup: ["ultraCalgar"]),
            Win("slot:armoury:1:3", lineup: ["ultraTitus"]),
        ]));

        var war = (await CurrentAsync(client))!;
        Assert.Equal(2, war.Attacks.Count);
        var titus = war.Attacks.Single(attack => attack.Id == manual.Id);
        Assert.Equal(("ultraTitus", 40), (titus.Characters[0].UnitId, titus.Characters[0].XpLevel));
        var calgar = war.Attacks.Single(attack => attack.Id != manual.Id);
        Assert.Equal("ultraCalgar", calgar.Characters[0].UnitId);
    }

    [Fact]
    public async Task AHandLoggedAttackWithNoResultIsAdoptedNotRepeated()
    {
        var client = await ClientAsync();
        await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, null), Ct));
        var manual = Assert.Single((await LogAsync(client, "Armoury", "ultraCalgar", null)).Attacks);

        await SyncAsync(client, Section(attacks: [Win(lineup: ["ultraCalgar"])]));

        var attack = Assert.Single((await CurrentAsync(client))!.Attacks);
        Assert.Equal((manual.Id, GuildWarAttackResult.Won), (attack.Id, attack.Result));
    }

    [Fact]
    public async Task EnemyNotesTheFileLacksAreKept()
    {
        var client = await ClientAsync();
        await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, null), Ct));
        await LogAsync(client, "Armoury", "ultraCalgar", GuildWarAttackResult.Lost, new GuildWarEnemyDto(
            [new("ultraCalgar", null, null, GuildWarEnemyUnitState.Damaged, 1200, 5000)], null, null, null, []));
        var loss = Win(lineup: ["ultraCalgar"], lost: ["ultraCalgar"]) with { Result = "lost", Enemy = Enemy(killed: false) };

        await SyncAsync(client, Section(attacks: [loss]));
        await SyncAsync(client, Section(hash: "g2", attacks: [loss]), FileTime.AddMinutes(30));

        var enemy = Assert.Single((await CurrentAsync(client))!.Attacks).Enemy!;
        var calgar = enemy.Characters.Single(unit => unit.UnitId == "ultraCalgar");
        Assert.Equal((GuildWarRarity.Epic, GuildWarEnemyUnitState.Damaged, 1200, 5000),
            (calgar.Rarity!.Value, calgar.State!.Value, calgar.HealthLeft!.Value, calgar.HealthMax!.Value));
        Assert.Null(enemy.Characters.Single(unit => unit.UnitId == "ultraTitus").State);
        Assert.Equal("LHE_Desert_03", enemy.BoardId);
    }

    [Fact]
    public async Task ASyncThatChangesOnlyTheCountsKeepsEveryRevision()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section(attacks: [Win(lineup: ["ultraCalgar"])]));
        var before = (await CurrentAsync(client))!;

        await SyncAsync(client, Section(hash: "g2", tokensLeft: 6, used: ["ultraCalgar", "ultraTitus"],
            attacks: [Win(lineup: ["ultraCalgar"])]), FileTime.AddMinutes(30));

        var after = (await CurrentAsync(client))!;
        Assert.Equal(4, after.TokensUsed);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(Assert.Single(before.Attacks).Revision, Assert.Single(after.Attacks).Revision);
        // The attack is still editable with the revision the player loaded.
        await OkWarAsync(await client.PutAsJsonAsync($"{WarsUrl}/{after.Id}/attacks/{before.Attacks[0].Id}",
            Edit(before.Attacks[0], notes: "kept"), Ct));
    }

    [Fact]
    public async Task AWarOfAnotherSeasonIsAdoptedWithoutBoardsItsSeasonLacks()
    {
        var client = await ClientAsync();
        await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest("guildWarSeasonA", 5, null), Ct));
        var logged = await LogAsync(client, "Bunker1", "ultraTitus", GuildWarAttackResult.Won,
            new GuildWarEnemyDto([], null, null, "C1_23", [new("EnvFortified_Local", 1)]), slot: 0);

        await SyncAsync(client, Section());

        var war = (await CurrentAsync(client))!;
        Assert.Equal((logged.Id, Season), (war.Id, war.SeasonId));
        var bunker = war.Attacks.Single(attack => attack.ZoneId == "Bunker1");
        Assert.Null(bunker.Enemy!.BoardId);
        Assert.Equal([new GuildWarEnemyBuffDto("EnvFortified_Local", 1)], bunker.Enemy.Buffs);
        await OkWarAsync(await client.PutAsJsonAsync($"{WarsUrl}/{war.Id}/attacks/{bunker.Id}",
            Edit(bunker, notes: "still editable"), Ct));
    }

    [Fact]
    public async Task AWarWithZonesTheGamesSeasonLacksIsNotAdopted()
    {
        var client = await ClientAsync();
        var logged = await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest("guildWarSeasonD", 5, null), Ct));
        await LogAsync(client, "ComsStation", "ultraTitus", GuildWarAttackResult.Won, slot: 0);

        await SyncAsync(client, Section());

        var war = (await CurrentAsync(client))!;
        Assert.NotEqual(logged.Id, war.Id);
        var past = (await client.GetFromJsonAsync<PastGuildWarsResponse>(WarsUrl, Ct))!;
        Assert.Equal("guildWarSeasonD", past.Items.Single(item => item.Id == logged.Id).SeasonId);
    }

    [Fact]
    public async Task ANewGameWarEndsTheCurrentOneAndAnOldFileCannotEndALaterWar()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section());
        var first = (await CurrentAsync(client))!;

        await SyncAsync(client, Section(
            hash: "next", gameWarId: "guild_war_20261213_0140",
            startsOn: StartsOn.AddDays(3), endsOn: EndsOn.AddDays(3)), FileTime.AddDays(3));

        var second = (await CurrentAsync(client))!;
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("guild_war_20261213_0140", second.Sync!.GameWarId);
        var past = (await client.GetFromJsonAsync<PastGuildWarsResponse>(WarsUrl, Ct))!;
        Assert.Equal(first.Id, Assert.Single(past.Items).Id);
    }

    [Fact]
    public async Task AWarAlreadySyncedIsUpdatedEvenWhenItEnded()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section());
        var first = (await CurrentAsync(client))!;
        await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, first.Id), Ct);

        await SyncAsync(client, Section(hash: "g2", tokensLeft: 0), FileTime.AddHours(1));

        var past = (await client.GetFromJsonAsync<PastGuildWarsResponse>(WarsUrl, Ct))!;
        Assert.Equal(10, past.Items.Single(war => war.Id == first.Id).TokensUsed);
        Assert.Null((await CurrentAsync(client))!.Sync);
    }

    [Fact]
    public async Task AnEmptyWarStartedDuringTheGamesWarGivesWayToIt()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section());
        var first = (await CurrentAsync(client))!;
        var started = await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, first.Id), Ct));

        await SyncAsync(client, Section(hash: "g2", tokensLeft: 6), FileTime.AddHours(1));

        var current = (await CurrentAsync(client))!;
        Assert.Equal((first.Id, 4), (current.Id, current.Sync!.TokensUsed));
        var past = (await client.GetFromJsonAsync<PastGuildWarsResponse>(WarsUrl, Ct))!;
        Assert.DoesNotContain(past.Items, war => war.Id == started.Id);
    }

    [Fact]
    public async Task AWarWithAnAttackStartedDuringTheGamesWarStaysCurrent()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section());
        var first = (await CurrentAsync(client))!;
        await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, first.Id), Ct));
        var logged = await LogAsync(client, "Bunker1", "ultraApothecary", GuildWarAttackResult.Lost);

        await SyncAsync(client, Section(hash: "g2", tokensLeft: 6), FileTime.AddHours(1));

        Assert.Equal(logged.Id, (await CurrentAsync(client))!.Id);
    }

    [Fact]
    public async Task AWarOnlySyncLeavesTheOverridesAlone()
    {
        var client = await ClientAsync();

        var first = await SyncAsync(client, Section());
        // A new game war ends the current one, which saves before the rest of the sync.
        var next = await SyncAsync(client, Section(hash: "g2", gameWarId: "guild_war_next", startsOn: Now.AddHours(-1)),
            FileTime.AddHours(1));

        Assert.Equal((0, 0), (first.Revision, next.Revision));
        Assert.Equal("guild_war_next", (await CurrentAsync(client))!.Sync!.GameWarId);
    }

    [Fact]
    public async Task ALevelTheCatalogLacksSkipsOnlyTheWar()
    {
        var client = await ClientAsync();
        var request = Request(Section(level: 6)) with
        {
            Sections = new(null, null, new LinkOnslaughtSection("o1", [new("Imperial", 3)]), Section(level: 6)),
        };

        var response = await client.PostAsJsonAsync(SyncUrl, request, Ct);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        var result = (await response.Content.ReadFromJsonAsync<LinkSyncResponse>(Ct))!;
        Assert.Equal(new LinkSyncSectionResult("updated", 0, 1), result.Sections.GuildWar);
        Assert.Equal("updated", result.Sections.Onslaught!.Status);
        Assert.Null(await CurrentAsync(client));
    }

    [Fact]
    public async Task AWinAfterALossOnTheSameSlotIsNotCreditedWithTheLossesKills()
    {
        var client = await ClientAsync();
        var defenders = Enemy();
        var loss = Win("slot:r2c1h0s3:1", lineup: ["ultraApothecary"], lost: ["ultraApothecary"]) with
        {
            Result = "lost",
            AttackedAt = FileTime.AddHours(-2),
            Enemy = defenders with { Characters = [defenders.Characters[0], defenders.Characters[1] with { Killed = false }] },
        };

        await SyncAsync(client, Section(attacks: [loss, Win(lineup: ["ultraCalgar"])]));
        await SyncAsync(client, Section(hash: "g2", attacks: [loss, Win(lineup: ["ultraCalgar"])]), FileTime.AddMinutes(30));

        var war = (await CurrentAsync(client))!;
        var win = war.Attacks.Single(attack => attack.Result == GuildWarAttackResult.Won);
        Assert.Equal(
            [("ultraCalgar", GuildWarEnemyUnitState.KilledEarlier), ("ultraTitus", GuildWarEnemyUnitState.Killed)],
            win.Enemy!.Characters.Select(unit => (unit.UnitId, unit.State!.Value)));
        var lost = war.Attacks.Single(attack => attack.Result == GuildWarAttackResult.Lost);
        Assert.Equal(GuildWarEnemyUnitState.Killed, lost.Enemy!.Characters[0].State);
    }

    [Fact]
    public async Task ASyncedWinWithoutItsLineupCanBeEditedAndAHandLoggedAttackStillNeedsOne()
    {
        var client = await ClientAsync();
        var war = await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, null), Ct));
        var manual = Assert.Single((await LogAsync(client, "Bunker1", "ultraApothecary", GuildWarAttackResult.Lost)).Attacks);
        await SyncAsync(client, Section(attacks: [Win()]));
        var synced = (await CurrentAsync(client))!.Attacks.Single(attack => attack.Source == "link");

        var edited = await OkWarAsync(await client.PutAsJsonAsync($"{WarsUrl}/{war.Id}/attacks/{synced.Id}",
            Edit(synced, notes: "from the game"), Ct));
        var refused = await client.PutAsJsonAsync($"{WarsUrl}/{war.Id}/attacks/{manual.Id}", Edit(manual, characters: []), Ct);

        Assert.Equal("from the game", edited.Attacks.Single(attack => attack.Id == synced.Id).Notes);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task AHandLoggedAttackOnAnotherZoneIsMatchedByItsUnits()
    {
        var client = await ClientAsync();
        await OkWarAsync(await client.PostAsJsonAsync(WarsUrl, new StartGuildWarRequest(Season, 5, null), Ct));
        var manual = Assert.Single((await LogAsync(client, "Bunker1", "ultraCalgar", GuildWarAttackResult.Lost, slot: 1)).Attacks);

        await SyncAsync(client, Section(attacks: [Win(lineup: ["ultraCalgar"])]));

        var war = (await CurrentAsync(client))!;
        var attack = Assert.Single(war.Attacks);
        Assert.Equal((manual.Id, "Armoury", 3, GuildWarAttackResult.Won), (attack.Id, attack.ZoneId, attack.Slot, attack.Result));
        // The war stays editable: no unit is deployed twice.
        await OkWarAsync(await client.PutAsJsonAsync($"{WarsUrl}/{war.Id}/attacks/{attack.Id}", Edit(attack, notes: "moved"), Ct));
    }

    [Fact]
    public async Task UnknownZonesAreSkippedAndAnUnknownSeasonWritesNothing()
    {
        var client = await ClientAsync();

        var partly = await SyncAsync(client, Section(attacks: [Win(), Win("slot:x", zoneId: "NotAZone")]));
        Assert.Equal(new LinkSyncSectionResult("updated", 1, 1), partly.Sections.GuildWar);

        var other = await ClientAsync();
        var unknown = await SyncAsync(other, Section(seasonId: "guildWarSeasonGone"));
        Assert.Equal(new LinkSyncSectionResult("updated", 0, 1), unknown.Sections.GuildWar);
        Assert.Null(await CurrentAsync(other));
        Assert.Equal(HttpStatusCode.NoContent, (await other.GetAsync(SyncUrl, Ct)).StatusCode);
    }

    [Fact]
    public async Task HandLoggedAttacksKeepTodaysRulesAfterASync()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section());

        // A unit the file says was used but no attack holds can still be logged (it is that attack's lineup).
        var war = await OkWarAsync(await client.PostAsJsonAsync(AttacksUrl, new CreateGuildWarAttackRequest(
            "Bunker1", 0, [Unit("ultraApothecary")], null, GuildWarAttackResult.Lost, null, null, null, null, null,
            null, null), Ct));

        Assert.Equal(2, war.Attacks.Count);
        Assert.Equal(3, war.TokensUsed);
        Assert.Null(war.Attacks.Single(attack => attack.ZoneId == "Bunker1").Source);
    }

    [Theory]
    [InlineData("tie", 0, 0)]
    [InlineData("won", 5, 0)]
    [InlineData("won", 0, 9)]
    public async Task MalformedAttacksAreRejected(string result, int row, int slot)
    {
        var client = await ClientAsync();
        var attack = Win() with { Result = result, Row = row, Slot = slot };

        var response = await client.PostAsJsonAsync(SyncUrl, Request(Section(attacks: [attack])), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(await CurrentAsync(client));
    }

    [Fact]
    public async Task TheSectionShowsInTheLastSync()
    {
        var client = await ClientAsync();
        await SyncAsync(client, Section());

        var state = await client.GetFromJsonAsync<LinkSyncStateResponse>(SyncUrl, Ct);

        Assert.Equal("guildWar", Assert.Single(state!.Sections).Name);
    }
}
