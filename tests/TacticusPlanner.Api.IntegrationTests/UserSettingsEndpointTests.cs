using System.Net;
using System.Net.Http.Json;
using TacticusPlanner.Api.Features.UserSettings;
using RaidCampaignType = TacticusPlanner.Domain.UserSettings.RaidCampaignType;
using RaidLocation = TacticusPlanner.Domain.UserSettings.RaidLocation;
using RaidMaterial = TacticusPlanner.Domain.UserSettings.RaidMaterial;
using XpIncomeCalculator = TacticusPlanner.Domain.UserSettings.XpIncomeCalculator;

namespace TacticusPlanner.Api.IntegrationTests;

public sealed class UserSettingsEndpointTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private static readonly string[] UnknownPreferences = ["NotAPreference"];

    [Fact]
    public async Task GetCreatesProfileDefaultsAndPutPersistsSupportedValues()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var initial = await client.GetFromJsonAsync<UserSettingsResponse>(
            "/api/v1/settings",
            TestContext.Current.CancellationToken
        );

        Assert.NotNull(initial);
        Assert.Equal(288, initial.DailyEnergy);
        Assert.Equal(XpBookRarity.Legendary, initial.XpBookRarity);
        Assert.Empty(initial.Preferences);
        Assert.Equal(1, initial.Revision);

        var response = await client.PutAsJsonAsync(
            "/api/v1/settings",
            new UpdateUserSettingsRequest(538, XpBookRarity.Epic, initial.Revision),
            TestContext.Current.CancellationToken
        );
        response.EnsureSuccessStatusCode();
        var updated = await response.Content.ReadFromJsonAsync<UserSettingsResponse>(TestContext.Current.CancellationToken);

        Assert.NotNull(updated);
        Assert.Equal(538, updated.DailyEnergy);
        Assert.Equal(XpBookRarity.Epic, updated.XpBookRarity);
        Assert.Equal(2, updated.Revision);
    }

    [Fact]
    public async Task PreferencesAreWrittenAndKeptWhenOmitted()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var initial = await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct);
        Assert.NotNull(initial);

        var on = await PutAsync(new UpdateUserSettingsRequest(
            288, XpBookRarity.Legendary, initial.Revision,
            Preferences:
            [
                UserPreference.LegendaryEventSkipDailyAds,
                UserPreference.LegendaryEventShowPaidOptions,
                UserPreference.LegendaryEventSkipDailyAds,
            ]));
        Assert.Equal(
            [UserPreference.LegendaryEventShowPaidOptions, UserPreference.LegendaryEventSkipDailyAds],
            on.Preferences);

        // A write without the field (an older client) keeps the stored preferences.
        var kept = await PutAsync(new UpdateUserSettingsRequest(538, XpBookRarity.Legendary, on.Revision));
        Assert.Equal(on.Preferences, kept.Preferences);
        Assert.Equal(538, kept.DailyEnergy);

        var read = await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct);
        Assert.Equal(on.Preferences, read!.Preferences);

        var off = await PutAsync(new UpdateUserSettingsRequest(538, XpBookRarity.Legendary, kept.Revision, Preferences: []));
        Assert.Empty(off.Preferences);

        async Task<UserSettingsResponse> PutAsync(UpdateUserSettingsRequest request)
        {
            var response = await client.PutAsJsonAsync("/api/v1/settings", request, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<UserSettingsResponse>(ct))!;
        }
    }

    [Fact]
    public async Task RaidReadinessIsSharedUntilThePlayerOptsOut()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var initial = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.DoesNotContain(UserPreference.GuildRaidHideReadiness, initial.Preferences);

        var hidden = await client.PutAsJsonAsync("/api/v1/settings", new UpdateUserSettingsRequest(
            288, XpBookRarity.Legendary, initial.Revision, Preferences: [UserPreference.GuildRaidHideReadiness]), ct);
        var saved = (await hidden.Content.ReadFromJsonAsync<UserSettingsResponse>(ct))!;
        Assert.Equal([UserPreference.GuildRaidHideReadiness], saved.Preferences);
        Assert.Equal(initial.Revision + 1, saved.Revision);

        // An older client that sends no preferences keeps the opt-out.
        (await client.PutAsJsonAsync("/api/v1/settings", new UpdateUserSettingsRequest(
            538, XpBookRarity.Legendary, saved.Revision), ct)).EnsureSuccessStatusCode();
        var read = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.Equal([UserPreference.GuildRaidHideReadiness], read.Preferences);
    }

    [Fact]
    public async Task RaidableOnlyPlanningIsOffUntilThePlayerTurnsItOn()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var initial = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.DoesNotContain(UserPreference.PlanRaidableOnly, initial.Preferences);

        var before = await PutAsync(new UpdateUserSettingsRequest(
            538, XpBookRarity.Epic, initial.Revision, Preferences: [UserPreference.GuildRaidHideReadiness]));
        var on = await PutAsync(new UpdateUserSettingsRequest(
            538, XpBookRarity.Epic, before.Revision,
            Preferences: [UserPreference.GuildRaidHideReadiness, UserPreference.PlanRaidableOnly]));
        Assert.Equal(before.Revision + 1, on.Revision);

        // An older client that sends no preferences keeps the choice.
        await PutAsync(new UpdateUserSettingsRequest(538, XpBookRarity.Epic, on.Revision));
        var read = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.Equal([UserPreference.GuildRaidHideReadiness, UserPreference.PlanRaidableOnly], read.Preferences);
        Assert.Equal(538, read.DailyEnergy);
        Assert.Equal(XpBookRarity.Epic, read.XpBookRarity);

        await PutAsync(new UpdateUserSettingsRequest(
            538, XpBookRarity.Epic, read.Revision, Preferences: [UserPreference.GuildRaidHideReadiness]));
        var off = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.Equal([UserPreference.GuildRaidHideReadiness], off.Preferences);

        async Task<UserSettingsResponse> PutAsync(UpdateUserSettingsRequest request)
        {
            var response = await client.PutAsJsonAsync("/api/v1/settings", request, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<UserSettingsResponse>(ct))!;
        }
    }

    [Fact]
    public async Task ExcludedRaidLocationsAreSavedAndKeptByOlderClients()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var initial = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.Empty(initial.ExcludedRaidLocations);
        var epicMirror = new RaidLocation(RaidMaterial.Epic, RaidCampaignType.Mirror);
        var shardEarly = new RaidLocation(RaidMaterial.Shard, RaidCampaignType.Early);

        var saved = await PutAsync(new UpdateUserSettingsRequest(
            288, XpBookRarity.Legendary, initial.Revision, ExcludedRaidLocations: [shardEarly, epicMirror, epicMirror]));
        Assert.Equal([epicMirror, shardEarly], saved.ExcludedRaidLocations);

        // An older client that sends no locations keeps them.
        await PutAsync(new UpdateUserSettingsRequest(538, XpBookRarity.Legendary, saved.Revision));
        var kept = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.Equal([epicMirror, shardEarly], kept.ExcludedRaidLocations);

        var cleared = await PutAsync(new UpdateUserSettingsRequest(
            538, XpBookRarity.Legendary, kept.Revision, ExcludedRaidLocations: []));
        Assert.Empty(cleared.ExcludedRaidLocations);

        async Task<UserSettingsResponse> PutAsync(UpdateUserSettingsRequest request)
        {
            var response = await client.PutAsJsonAsync("/api/v1/settings", request, ct);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<UserSettingsResponse>(ct))!;
        }
    }

    [Fact]
    public async Task XpIncomeIsSavedAsAWholeAndKeptByOlderClients()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var initial = await GetAsync();
        Assert.Equal(new XpIncome(null, null), initial.XpIncome);
        var answers = GoalsTestHelpers.XpAnswers(raidLoops: 2);

        await PutAsync(new XpIncome(null, answers));
        Assert.Equal(new XpIncome(null, answers), (await GetAsync()).XpIncome);

        // An older client that sends no XP income keeps it.
        await PutAsync(null);
        Assert.Equal(new XpIncome(null, answers), (await GetAsync()).XpIncome);

        var changed = answers with { RaidLoops = 5 };
        await PutAsync(new XpIncome(25_000, changed));
        Assert.Equal(new XpIncome(25_000, changed), (await GetAsync()).XpIncome);

        await PutAsync(new XpIncome(null, null));
        Assert.Equal(new XpIncome(null, null), (await GetAsync()).XpIncome);

        async Task<UserSettingsResponse> GetAsync() =>
            (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;

        async Task PutAsync(XpIncome? xpIncome)
        {
            var response = await client.PutAsJsonAsync(
                "/api/v1/settings",
                new UpdateUserSettingsRequest(
                    288, XpBookRarity.Legendary, (await GetAsync()).Revision, XpIncome: xpIncome),
                ct);
            response.EnsureSuccessStatusCode();
        }
    }

    [Fact]
    public async Task PutRejectsAnXpIncomeOutOfRange()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var initial = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        XpIncome[] invalid =
        [
            new(-1, null),
            new(null, GoalsTestHelpers.XpAnswers(raidLoops: -1)),
            new(null, GoalsTestHelpers.XpAnswers() with { CrusadeBooksPerWeek = 5 }),
            new(null, GoalsTestHelpers.XpAnswers() with { EliteEnergyPerDay = XpIncomeCalculator.MaxEnergyPerDay + 1 }),
            new(null, GoalsTestHelpers.XpAnswers() with { NonEliteEnergyPerDay = XpIncomeCalculator.MaxEnergyPerDay + 1 }),
        ];

        foreach (var xpIncome in invalid)
        {
            var response = await client.PutAsJsonAsync(
                "/api/v1/settings",
                new UpdateUserSettingsRequest(288, XpBookRarity.Legendary, initial.Revision, XpIncome: xpIncome), ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task HiddenTilePartsAreSavedApartFromPreferencesAndKeptByOlderClients()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var initial = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.Empty(initial.LegendaryEventTileHidden);

        var put = await client.PutAsJsonAsync("/api/v1/settings", new UpdateUserSettingsRequest(
            288, XpBookRarity.Legendary, initial.Revision, [UserPreference.LegendaryEventSkipDailyAds],
            [LegendaryEventTilePart.PassiveAbility, LegendaryEventTilePart.Name, LegendaryEventTilePart.Name]), ct);
        var saved = (await put.Content.ReadFromJsonAsync<UserSettingsResponse>(ct))!;
        Assert.Equal([LegendaryEventTilePart.Name, LegendaryEventTilePart.PassiveAbility], saved.LegendaryEventTileHidden);
        Assert.Equal([UserPreference.LegendaryEventSkipDailyAds], saved.Preferences);

        // A client that sends neither list keeps both.
        (await client.PutAsJsonAsync("/api/v1/settings", new UpdateUserSettingsRequest(
            538, XpBookRarity.Legendary, saved.Revision), ct)).EnsureSuccessStatusCode();
        var read = (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct))!;
        Assert.Equal([LegendaryEventTilePart.Name, LegendaryEventTilePart.PassiveAbility], read.LegendaryEventTileHidden);
        Assert.Equal([UserPreference.LegendaryEventSkipDailyAds], read.Preferences);
    }

    [Fact]
    public async Task PutRejectsAnUnknownPreference()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var ct = TestContext.Current.CancellationToken;
        var initial = await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", ct);

        var response = await client.PutAsync(
            "/api/v1/settings",
            JsonContent.Create(new
            {
                dailyEnergy = 288,
                xpBookRarity = "Legendary",
                revision = initial!.Revision,
                preferences = UnknownPreferences,
            }),
            ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PutRejectsUnsupportedEnergy()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await client.PutAsJsonAsync(
            "/api/v1/settings",
            new UpdateUserSettingsRequest(300, XpBookRarity.Legendary, 0),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("Godly")]
    [InlineData("")]
    public async Task PutRejectsUnsupportedXpBookRarity(string xpBookRarity)
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var response = await client.SendRawJsonAsync(
            HttpMethod.Put,
            "/api/v1/settings",
            $$"""{"dailyEnergy":288,"xpBookRarity":"{{xpBookRarity}}","revision":0}""");

        await response.AssertFieldRejectedAsync("xpBookRarity");

        var unchanged = await client.GetFromJsonAsync<UserSettingsResponse>(
            "/api/v1/settings",
            TestContext.Current.CancellationToken
        );
        Assert.NotNull(unchanged);
        Assert.Equal(XpBookRarity.Legendary, unchanged.XpBookRarity);
        Assert.Equal(1, unchanged.Revision);
    }

    [Fact]
    public async Task PutRejectsMissingXpBookRarity()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);

        var payload = new { DailyEnergy = 288, Revision = 0 };
        var response = await client.PutAsJsonAsync(
            "/api/v1/settings",
            payload,
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var unchanged = await client.GetFromJsonAsync<UserSettingsResponse>(
            "/api/v1/settings",
            TestContext.Current.CancellationToken
        );
        Assert.NotNull(unchanged);
        Assert.Equal(XpBookRarity.Legendary, unchanged.XpBookRarity);
        Assert.Equal(1, unchanged.Revision);
    }

    [Fact]
    public async Task PutRejectsAStaleRevision()
    {
        var client = await GoalsTestHelpers.CreateProvisionedClientAsync(factory);
        var current = await client.GetFromJsonAsync<UserSettingsResponse>(
            "/api/v1/settings",
            TestContext.Current.CancellationToken
        );

        var response = await client.PutAsJsonAsync(
            "/api/v1/settings",
            new UpdateUserSettingsRequest(378, XpBookRarity.Legendary, current!.Revision - 1),
            TestContext.Current.CancellationToken
        );

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
