using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.Api.Features.LinkSync;

/// <summary>
/// Maps the game file's sections to override records through the game catalog. Ids the catalog does not know
/// (a MoW or campaign newer than the datamine) are skipped and counted, never stored.
/// </summary>
public static class LinkSyncMapper
{
    public static readonly string[] Alliances = ["Imperial", "Xenos", "Chaos"];

    private static readonly string[] OnslaughtSectors = ["Stone", "Iron", "Bronze", "Silver", "Gold", "Diamond", "Adamantine"];
    private const int OnslaughtTiersPerSector = 3;
    public const int OnslaughtMaxTier = 21;

    private static readonly HashSet<string> RegularCampaignTypes =
        new(["Standard", "Mirror", "Elite", "EliteMirror"], StringComparer.Ordinal);

    public sealed record IncursionMapping(
        IReadOnlyList<IncursionBattleProgressOverrideRecord> Records,
        IReadOnlySet<string> CoveredMowIds,
        int Skipped);

    public sealed record CampaignMapping(
        IReadOnlyList<BattleProgressOverrideRecord> Records,
        IReadOnlySet<string> CoveredBattleIds,
        int Skipped);

    public static IncursionMapping MapIncursion(LinkIncursionSection section, GameCatalogSnapshot catalog)
    {
        var incursions = catalog.IncursionViews.ToDictionary(incursion => incursion.MowId, StringComparer.Ordinal);
        var records = new List<IncursionBattleProgressOverrideRecord>();
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var mow in section.Mows)
        {
            if (!incursions.TryGetValue(mow.MowId, out var incursion))
            {
                skipped += mow.Tiers.Sum(tier => tier.Levels.Count);
                continue;
            }

            covered.Add(mow.MowId);
            foreach (var tier in mow.Tiers)
            {
                var catalogTier = incursion.Tiers.FirstOrDefault(candidate => candidate.Index == tier.TierIndex);
                foreach (var level in tier.Levels)
                {
                    var node = catalogTier?.Nodes.FirstOrDefault(candidate => candidate.Index == level.NodeIndex);
                    if (node is not { Kind: "battle", BattleId: { } battleId }
                        || !catalogTier!.Battles.Any(battle => string.Equals(battle.Id, battleId, StringComparison.Ordinal)))
                    {
                        skipped++;
                        continue;
                    }

                    // Two nodes of one tier can name the same battle; keep the better result once.
                    var existing = records.FindIndex(record =>
                        record.MowId == mow.MowId && record.TierIndex == tier.TierIndex && record.BattleId == battleId);
                    if (existing >= 0)
                    {
                        records[existing].Stars = Math.Max(records[existing].Stars, level.Stars);
                        continue;
                    }

                    records.Add(new IncursionBattleProgressOverrideRecord
                    {
                        MowId = mow.MowId,
                        TierIndex = tier.TierIndex,
                        BattleId = battleId,
                        Stars = level.Stars,
                    });
                }
            }
        }

        return new(records, covered, skipped);
    }

    public static CampaignMapping MapCampaigns(LinkCampaignsSection section, GameCatalogSnapshot catalog)
    {
        var regularGroups = catalog.CampaignDefinitionViews
            .Where(IsRegularCampaign)
            .Select(group => group.GroupId)
            .ToHashSet(StringComparer.Ordinal);
        var records = new List<BattleProgressOverrideRecord>();
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var group in section.Groups)
        {
            if (!regularGroups.Contains(group.GroupId)
                || !catalog.CampaignBattlesByGroup.TryGetValue(group.GroupId, out var battles))
            {
                skipped += group.Battles.Count;
                continue;
            }

            var byIndex = battles.ToDictionary(battle => battle.BattleIndex);
            foreach (var battle in battles)
            {
                covered.Add(battle.Id);
            }

            foreach (var entry in group.Battles)
            {
                if (!byIndex.TryGetValue(entry.BattleIndex, out var battle))
                {
                    skipped++;
                    continue;
                }

                // Records stay sparse: no record means 3 medals with Lightning Victory wherever the battle has one.
                var missedLightning = battle.LightningVictoryTurns is not null && !entry.LightningVictory;
                if (entry.Stars >= 3 && !missedLightning)
                {
                    continue;
                }

                records.Add(new BattleProgressOverrideRecord
                {
                    BattleId = battle.Id,
                    Medals = entry.Stars,
                    LightningVictory = missedLightning ? false : null,
                });
            }
        }

        return new(records, covered, skipped);
    }

    public static IReadOnlyList<OnslaughtProgressOverrideRecord> MapOnslaught(LinkOnslaughtSection section) =>
        section.Alliances
            .Select(alliance => new OnslaughtProgressOverrideRecord
            {
                Alliance = Alliances.First(name =>
                    string.Equals(name, alliance.Alliance, StringComparison.OrdinalIgnoreCase)),
                Sector = OnslaughtSectors[(alliance.HighestUnlockedTier - 1) / OnslaughtTiersPerSector],
                Tier = (alliance.HighestUnlockedTier - 1) % OnslaughtTiersPerSector + 1,
            })
            .ToArray();

    private static bool IsRegularCampaign(GameCatalogCampaignDefinitionView group) =>
        group.Types.Count > 0
        && group.Types.All(RegularCampaignTypes.Contains)
        && !string.Equals(group.ReleaseType, "event", StringComparison.OrdinalIgnoreCase);
}
