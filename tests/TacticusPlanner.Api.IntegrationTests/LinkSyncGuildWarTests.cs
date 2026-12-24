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
