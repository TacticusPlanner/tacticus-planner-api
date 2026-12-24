using TacticusPlanner.Api.Features.UserSettings;
using TacticusPlanner.Api.Features.V1Import;
using RaidCampaignType = TacticusPlanner.Domain.UserSettings.RaidCampaignType;
using RaidLocation = TacticusPlanner.Domain.UserSettings.RaidLocation;
using RaidMaterial = TacticusPlanner.Domain.UserSettings.RaidMaterial;

namespace TacticusPlanner.Api.IntegrationTests;

/// <summary><c>v1-planning-settings-import</c>: the <c>planningSettings</c> part of <c>POST /account/v1-import</c>.</summary>
public sealed class V1PlanningSettingsImportEndpointTests(PlannerApiFactory factory) : IClassFixture<PlannerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<HttpClient> ClientAsync() =>
        GoalsTestHelpers.CreateProvisionedClientAsync(factory, $"v1-planning-settings-{Guid.NewGuid()}");

    private async Task<ImportPartResult> ImportAsync(
        HttpClient client, V1PlanningSettingsImportData source, bool selected = true)
    {
        var username = factory.V1Client.ConfigureProfile(new TacticusV1Profile(null, null) { PlanningSettings = source });
        var response = await client.PostAsJsonAsync(
            "/api/v1/account/v1-import",
            new ImportV1ProfileRequest(
                username, FakeTacticusV1Client.ValidPassword,
                new ImportV1Selection(false, false, false, false, !selected, false, PlanningSettings: selected)),
            Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<ImportV1ProfileResponse>(Ct))!.PlanningSettings;
    }

    private static async Task<UserSettingsResponse> SettingsAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<UserSettingsResponse>("/api/v1/settings", Ct))!;

    [Fact]
    public async Task DailyEnergyReplacesTheAccountsAndKeepsTheOtherSettings()
    {
        var client = await ClientAsync();
        var initial = await SettingsAsync(client);
        (await client.PutAsJsonAsync("/api/v1/settings", new UpdateUserSettingsRequest(
            438, XpBookRarity.Epic, initial.Revision, [UserPreference.GuildRaidHideReadiness],
            [LegendaryEventTilePart.Relic]), Ct)).EnsureSuccessStatusCode();

        var part = await ImportAsync(client, V1PlanningSettingsImportData.Valid(638));

        Assert.Equal((ImportPartStatus.Imported, null), (part.Status, part.Code));
        var settings = await SettingsAsync(client);
        Assert.Equal((638, XpBookRarity.Epic, initial.Revision + 2), (settings.DailyEnergy, settings.XpBookRarity, settings.Revision));
        Assert.Equal([UserPreference.GuildRaidHideReadiness], settings.Preferences);
        Assert.Equal([LegendaryEventTilePart.Relic], settings.LegendaryEventTileHidden);
    }

    [Fact]
    public async Task AnOldV1AmountIsAdjustedOnAnAccountWithoutSettings()
    {
        var client = await ClientAsync();

        var part = await ImportAsync(client, V1PlanningSettingsImportData.Valid(338));

        Assert.Equal((ImportPartStatus.Imported, "daily_energy_adjusted"), (part.Status, part.Code));
        Assert.Equal(378, (await SettingsAsync(client)).DailyEnergy);
    }

    [Fact]
    public async Task XpIncomeReplacesTheAccountsOnlyWhenV1HasOne()
    {
        var client = await ClientAsync();
        var answers = GoalsTestHelpers.XpAnswers(raidLoops: 3);

        await ImportAsync(client, V1PlanningSettingsImportData.Valid(288, xpIncome: new V1XpIncome(null, answers, "Epic")));
        var calculated = await SettingsAsync(client);
        Assert.Equal(new XpIncome(null, answers), calculated.XpIncome);
        Assert.Equal(XpBookRarity.Epic, calculated.XpBookRarity);

        // V1 has books per day typed and an untouched calculator: the account keeps its answers.
        await ImportAsync(client, V1PlanningSettingsImportData.Valid(288, xpIncome: new V1XpIncome(5_000, null, "Epic")));
        Assert.Equal(new XpIncome(5_000, answers), (await SettingsAsync(client)).XpIncome);

        await ImportAsync(client, V1PlanningSettingsImportData.Valid(288));
        Assert.Equal(new XpIncome(5_000, answers), (await SettingsAsync(client)).XpIncome);

        // Only the book rarity was changed in V1.
        await ImportAsync(client, V1PlanningSettingsImportData.Valid(288, xpIncome: new V1XpIncome(null, null, "Rare")));
        var rarityOnly = await SettingsAsync(client);
        Assert.Equal(new XpIncome(5_000, answers), rarityOnly.XpIncome);
        Assert.Equal(XpBookRarity.Rare, rarityOnly.XpBookRarity);
    }

    [Fact]
    public async Task RaidOrderAndLocationsReplaceTheAccountsOnlyWhenV1SavedThem()
    {
        var client = await ClientAsync();
        var epicMirror = new RaidLocation(RaidMaterial.Epic, RaidCampaignType.Mirror);

        await ImportAsync(client, V1PlanningSettingsImportData.Valid(
            288, combineGoals: true, new V1LocationStrategy(false, false, [epicMirror])));
        var custom = await SettingsAsync(client);
        Assert.Equal([UserPreference.PlanCombineGoals], custom.Preferences);
        Assert.Equal([epicMirror], custom.ExcludedRaidLocations);

        await ImportAsync(client, V1PlanningSettingsImportData.Valid(288));
        var kept = await SettingsAsync(client);
        Assert.Equal([UserPreference.PlanCombineGoals], kept.Preferences);
        Assert.Equal([epicMirror], kept.ExcludedRaidLocations);

        await ImportAsync(client, V1PlanningSettingsImportData.Valid(
            288, combineGoals: false, new V1LocationStrategy(true, false, [])));
        var fewest = await SettingsAsync(client);
        Assert.Equal([UserPreference.PlanFewerRaids], fewest.Preferences);
        Assert.Empty(fewest.ExcludedRaidLocations);
    }

    [Fact]
    public async Task AllLocationsIsReportedAsNotSupported()
    {
        var client = await ClientAsync();

        var part = await ImportAsync(client, V1PlanningSettingsImportData.Valid(
            338, locations: new V1LocationStrategy(false, true, [])));

        Assert.Equal((ImportPartStatus.Imported, "all_locations_not_supported"), (part.Status, part.Code));
        Assert.Equal(378, (await SettingsAsync(client)).DailyEnergy);
    }

    [Fact]
    public async Task CustomIsReportedAsUsingLeastEnergy()
    {
        var client = await ClientAsync();

        var part = await ImportAsync(client, V1PlanningSettingsImportData.Valid(
            338, locations: new V1LocationStrategy(false, false, [], Custom: true)));

        Assert.Equal((ImportPartStatus.Imported, "custom_uses_least_energy"), (part.Status, part.Code));
        Assert.Equal(378, (await SettingsAsync(client)).DailyEnergy);
    }

    [Fact]
    public async Task MissingAndInvalidEnergyLeaveTheAccountAlone()
    {
        var client = await ClientAsync();

        var missing = await ImportAsync(client, V1PlanningSettingsImportData.Missing());
        var invalid = await ImportAsync(client, V1PlanningSettingsImportData.Invalid());

        Assert.Equal((ImportPartStatus.Skipped, "missing_planning_settings"), (missing.Status, missing.Code));
        Assert.Equal((ImportPartStatus.Failed, "invalid_planning_settings"), (invalid.Status, invalid.Code));
        Assert.Equal(288, (await SettingsAsync(client)).DailyEnergy);
    }

    [Fact]
    public async Task NotSelectedLeavesTheEnergyAlone()
    {
        var client = await ClientAsync();

        var part = await ImportAsync(client, V1PlanningSettingsImportData.Valid(938), selected: false);

        Assert.Equal((ImportPartStatus.Skipped, "not_selected"), (part.Status, part.Code));
        Assert.Equal(288, (await SettingsAsync(client)).DailyEnergy);
    }
}
