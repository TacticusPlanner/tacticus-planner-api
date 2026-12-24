using TacticusPlanner.Api.Features.UserSettings;
using TacticusPlanner.Domain.UserSettings;
using UserSettingsResponse = TacticusPlanner.Api.Features.UserSettings.UserSettingsResponse;

namespace TacticusPlanner.Api.Tests;

public sealed class UserPreferencesTests
{
    [Fact]
    public void EveryPreferenceHasItsOwnBit()
    {
        var preferences = Enum.GetValues<UserPreference>();

        var flags = preferences.Select(preference => UserSettingsResponse.ToFlags([preference])).ToList();

        Assert.All(flags, flag => Assert.True(flag != UserPreferences.None && (flag & (flag - 1)) == 0));
        Assert.Equal(flags.Count, flags.Distinct().Count());
        Assert.Equal(preferences, UserSettingsResponse.ToList(UserSettingsResponse.ToFlags(preferences)));
    }

    [Fact]
    public void PlanRaidableOnlyKeepsItsStoredBit()
    {
        // Stored rows hold the number, so the bit must never move.
        Assert.Equal(8L, (long)UserSettingsResponse.ToFlags([UserPreference.PlanRaidableOnly]));
        Assert.Equal([UserPreference.PlanRaidableOnly], UserSettingsResponse.ToList((UserPreferences)8L));
    }

    [Fact]
    public void RaidOrderAndFewerRaidsKeepTheirStoredBits()
    {
        Assert.Equal(16L, (long)UserSettingsResponse.ToFlags([UserPreference.PlanCombineGoals]));
        Assert.Equal(32L, (long)UserSettingsResponse.ToFlags([UserPreference.PlanFewerRaids]));
    }

    [Fact]
    public void ExcludedRaidLocationsKeepTheirStoredFormAndDropUnknownOnes()
    {
        var stored = UserSettingsData.ToStoredLocations(
        [
            new RaidLocation(RaidMaterial.Shard, RaidCampaignType.Early),
            new RaidLocation(RaidMaterial.Epic, RaidCampaignType.Mirror),
            new RaidLocation(RaidMaterial.Epic, RaidCampaignType.Mirror),
        ]);

        Assert.Equal(["Epic:Mirror", "Shard:Early"], stored);
        Assert.Equal(
            [new RaidLocation(RaidMaterial.Epic, RaidCampaignType.Mirror)],
            new UserSettingsData { ExcludedRaidLocations = ["Epic:Mirror", "Epic:Moon", "7:Elite", "Epic"] }.ExcludedLocations());
        Assert.Empty(new UserSettingsData().ExcludedLocations());
    }

    [Fact]
    public void ToListDropsBitsNoPreferenceNames()
    {
        var flags = UserPreferences.LegendaryEventSkipDailyAds | (UserPreferences)(1L << 40);

        Assert.Equal([UserPreference.LegendaryEventSkipDailyAds], UserSettingsResponse.ToList(flags));
    }

    [Fact]
    public void LegacyWatchAdsOffFoldsIntoTheSkipFlag()
    {
        Assert.Equal(
            UserPreferences.LegendaryEventSkipDailyAds,
            new UserSettingsData { WatchAds = false }.EffectivePreferences);
        Assert.Equal(UserPreferences.None, new UserSettingsData { WatchAds = true }.EffectivePreferences);
        Assert.Equal(UserPreferences.None, new UserSettingsData().EffectivePreferences);
    }

    [Fact]
    public void AWriteMovesTheLegacyFieldAndKeepsTheRest()
    {
        var settings = new UserSettingsData
        {
            WatchAds = false,
            Preferences = UserPreferences.PlanCombineGoals,
            ExcludedRaidLocations = ["Epic:Mirror"],
        };

        settings.FoldLegacy();

        Assert.Null(settings.WatchAds);
        Assert.Equal(UserPreferences.PlanCombineGoals | UserPreferences.LegendaryEventSkipDailyAds, settings.Preferences);
        Assert.Equal(["Epic:Mirror"], settings.ExcludedRaidLocations);
    }

    [Fact]
    public void EveryTilePartHasItsOwnBit()
    {
        var parts = Enum.GetValues<LegendaryEventTilePart>();

        var flags = parts.Select(part => UserSettingsResponse.ToTileFlags([part])).ToList();

        Assert.All(flags, flag => Assert.True(flag != LegendaryEventTileParts.None && (flag & (flag - 1)) == 0));
        Assert.Equal(flags.Count, flags.Distinct().Count());
        Assert.Equal(parts, UserSettingsResponse.ToTileList(UserSettingsResponse.ToTileFlags(parts)));
        Assert.Empty(UserSettingsResponse.ToTileList((LegendaryEventTileParts)(1L << 40)));
    }
}
