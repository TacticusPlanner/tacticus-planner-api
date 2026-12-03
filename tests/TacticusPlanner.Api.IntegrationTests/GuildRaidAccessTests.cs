using System.Net;
using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.Guilds;
using UpstreamRole = TacticusPlanner.TacticusApi.Models.Guild.GuildRole;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary>The per-role raid access levels and the caller's effective level (<c>guild-raid-access</c>).</summary>
public sealed class GuildRaidAccessTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewGuildReadsTheDefaultsAndEachCallerTheirAccess()
    {
        var guild = await GuildRaidScenario.CreateAsync(
            factory, UpstreamRole.OFFICER, UpstreamRole.MEMBER, UpstreamRole.MEMBER, UpstreamRole.CO_LEADER);
        var (officer, member, rejected, coLeader) = (guild.Members[0], guild.Members[1], guild.Members[2], guild.Members[3]);
        await guild.ConfirmAsync(officer);
        await guild.ConfirmAsync(member);
        await guild.RejectAsync(rejected);
        // A rejection clears the account's Tacticus user id; entering it again links the still-rejected claim.
        await GuildRaidScenario.RelinkAsync(rejected);
        await guild.SyncAsync();

        var leaderView = await GuildRaidScenario.GuildOfAsync(guild.Leader.Client);
        Assert.Equal(new GuildRaidAccessSettings(GuildRaidAccessLevel.WholeGuild, GuildRaidAccessLevel.OwnAndAggregates),
            leaderView.RaidAccess);
        Assert.Equal(GuildRaidAccess.WholeGuild, leaderView.CallerRaidAccess);
        Assert.Equal(GuildRaidAccess.WholeGuild, (await GuildRaidScenario.GuildOfAsync(officer.Client)).CallerRaidAccess);
        Assert.Equal(GuildRaidAccess.OwnAndAggregates, (await GuildRaidScenario.GuildOfAsync(member.Client)).CallerRaidAccess);
        Assert.Equal(GuildRaidAccess.None, (await GuildRaidScenario.GuildOfAsync(rejected.Client)).CallerRaidAccess);

        // A pending caller still sees the levels, and only the guild's aggregates.
        var pending = await GuildRaidScenario.GuildOfAsync(coLeader.Client);
        Assert.Equal((GuildRaidAccess.GuildAggregates, GuildRaidAccessLevel.WholeGuild),
            (pending.CallerRaidAccess, pending.RaidAccess.Officer));
    }

    [Fact]
    public async Task ConfirmedLeadersChangeTheLevelsForTheNextRead()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER, UpstreamRole.MEMBER);
        var (officer, member) = (guild.Members[0], guild.Members[1]);
        await guild.ConfirmAsync(officer);
        await guild.ConfirmAsync(member);

        var response = await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "none", "wholeGuild");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<GuildRaidAccessResponse>(Ct))!;
        Assert.Equal((GuildRaidAccessLevel.None, GuildRaidAccessLevel.WholeGuild, GuildRaidAccess.WholeGuild),
            (body.RaidAccess.Officer, body.RaidAccess.Member, body.CallerRaidAccess));
        // None is the enum's default value, and must still round-trip rather than fall back to the column default.
        Assert.Equal(GuildRaidAccess.None, (await GuildRaidScenario.GuildOfAsync(officer.Client)).CallerRaidAccess);
        Assert.Equal(GuildRaidAccess.WholeGuild, (await GuildRaidScenario.GuildOfAsync(member.Client)).CallerRaidAccess);
    }

    [Fact]
    public async Task OnlyConfirmedLeadersChangeTheLevels()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.OFFICER, UpstreamRole.CO_LEADER);
        var (officer, coLeader) = (guild.Members[0], guild.Members[1]);
        await guild.ConfirmAsync(officer);

        await AssertProblemAsync(await GuildRaidScenario.SetAccessAsync(officer.Client, "own", "own"),
            HttpStatusCode.Forbidden, "guildVerificationRequired");
        await AssertProblemAsync(await GuildRaidScenario.SetAccessAsync(coLeader.Client, "own", "own"),
            HttpStatusCode.Forbidden, "guildVerificationRequired");

        await guild.ConfirmAsync(coLeader);
        Assert.Equal(HttpStatusCode.OK, (await GuildRaidScenario.SetAccessAsync(coLeader.Client, "own", "own")).StatusCode);
        Assert.Equal(new GuildRaidAccessSettings(GuildRaidAccessLevel.Own, GuildRaidAccessLevel.Own),
            (await GuildRaidScenario.GuildOfAsync(officer.Client)).RaidAccess);
    }

    [Fact]
    public async Task MissingOrUnknownLevelsChangeNothing()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);

        Assert.Equal(HttpStatusCode.BadRequest, (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "own", "everyone")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, null, "own")).StatusCode);

        Assert.Equal(new GuildRaidAccessSettings(GuildRaidAccessLevel.WholeGuild, GuildRaidAccessLevel.OwnAndAggregates),
            (await GuildRaidScenario.GuildOfAsync(guild.Leader.Client)).RaidAccess);
    }

    [Fact]
    public async Task TheLevelsShareTheSettingsRevision()
    {
        var guild = await GuildRaidScenario.CreateAsync(factory, UpstreamRole.MEMBER);

        var saved = await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "own", "own", revision: 0);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(1, (await saved.Content.ReadFromJsonAsync<GuildRaidAccessResponse>(Ct))!.Revision);

        await AssertProblemAsync(
            await GuildRaidScenario.SetAccessAsync(guild.Leader.Client, "none", "none", revision: 0),
            HttpStatusCode.Conflict, "concurrency");
        var settings = await guild.Leader.Client.GetFromJsonAsync<GuildRaidSettingsResponse>("/api/v1/guild/raid/settings", Ct);
        Assert.Equal(1, settings!.Revision);
        Assert.Equal(new GuildRaidAccessSettings(GuildRaidAccessLevel.Own, GuildRaidAccessLevel.Own),
            (await GuildRaidScenario.GuildOfAsync(guild.Leader.Client)).RaidAccess);
    }

    [Fact]
    public async Task CallerWithoutAGuildCannotSetLevels()
    {
        var (client, _) = await GuildTestHelpers.CreateGuildReadyClientAsync(factory);

        await AssertProblemAsync(
            await client.PutAsJsonAsync("/api/v1/guild/raid-access", new { revision = 0, officer = "own", member = "own" }, Ct),
            HttpStatusCode.Conflict, "guildNotLinked");
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string issueCode)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Contains($"\"{issueCode}\"", await response.Content.ReadAsStringAsync(Ct));
    }
}
