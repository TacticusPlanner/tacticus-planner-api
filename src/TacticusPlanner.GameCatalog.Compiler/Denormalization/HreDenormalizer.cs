using System.Globalization;
using System.Text.Json;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.GameCatalog.Denormalization;

internal static partial class GameCatalogDenormalizer
{
    /// <summary>Raw path of the datamine Hero Release Events.</summary>
    public const string DatamineHeroReleaseEventsPath = "gameconfig/liveEvents/heroReleaseEvent.json";

    /// <summary>Raw path of the datamine leaderboards.</summary>
    public const string DatamineLeaderboardsPath = "gameconfig/leaderboards.json";

    private const string HreEventPrefix = "hero_release_event_";
    private const string HreLeaderboardPrefix = "heroReleaseLeaderboard";
    private const string HreChestPrefix = "hre_progress_chest_";

    /// <summary>
    /// Builds one record per datamine Hero Release Event, ordered by id: the unlockable hero, how battles score points,
    /// the points milestones, the mission chain (from <c>questId</c> along <c>successorQuests</c>), the leaderboard
    /// (event N reads <c>heroReleaseLeaderboard</c> for N = 1, else <c>heroReleaseLeaderboard_N</c>) with each phase
    /// chest's currency and shards, the chest shop (event N's <c>hre_progress_chest_N_*</c> products, or every
    /// unnumbered <c>hre_progress_chest_*</c> product before 1.45, by chest id) and the Oh So Close offer.
    /// Since 1.45 an event lists <c>questGroups</c> instead of one <c>questId</c> chain: such an event serves no
    /// <c>missions</c> but <c>chains</c> (its own <c>hre&lt;N&gt;_</c> quests of each group, split along
    /// <c>successorQuests</c>) and the event currency of the Battle Pass groups it lists.
    /// </summary>
    /// <exception cref="InvalidOperationException">A source is missing or a reward is unmappable.</exception>
    public static IReadOnlyList<GameCatalogHre> ReadDatamineHres(DatamineHreSources sources, JsonSerializerOptions options)
    {
        return sources.Events
            .Select(source =>
            {
                var id = source.EventName;
                if (!id.StartsWith(HreEventPrefix, StringComparison.Ordinal)
                    || !int.TryParse(id[HreEventPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out var number))
                {
                    throw HreError(id, $"the event name must be {HreEventPrefix}N.");
                }

                var hero = source.UnlockableHero;
                var score = source.ScorePoints ?? throw HreError(id, "it has no scorePoints.");
                if (hero is not { HeroId: { Length: > 0 } heroId, BaseRarity: { Length: > 0 } baseRarity, MaxRarity: { Length: > 0 } maxRarity }
                    || source.TrackingFeaturedFaction is not { Length: > 0 } faction
                    || (source.QuestId is not { Length: > 0 } && source.QuestGroups is not { Count: > 0 })
                    || source.OhSoCloseOffer is not { Unlock: not null, Ascension: not null } ohSoClose)
                {
                    throw HreError(id, "it needs an unlockable hero, a featured faction, a questId or questGroups and an ohSoCloseOffer.");
                }

                var milestones = (score.Rewards ?? []).Select(reward => new GameCatalogHreMilestone(
                    reward.ScorePoints,
                    HreRewardAmount(id, reward.Reward ?? "", "hreCurrency") ?? throw HreError(id, $"milestone reward '{reward.Reward}' is not hreCurrency:N."))).ToArray();
                if (milestones.Length == 0 || milestones.Zip(milestones.Skip(1)).Any(pair => pair.Second.ScorePoints <= pair.First.ScorePoints))
                {
                    throw HreError(id, "its milestones must exist with strictly increasing scorePoints.");
                }

                return new GameCatalogHre(
                    id,
                    heroId,
                    baseRarity,
                    maxRarity,
                    faction,
                    source.GameModes ?? [],
                    new GameCatalogHreScorePoints(
                        score.CampaignScorePointsDifficultyMultiplier,
                        score.CampaignScorePointsLightningVictoryDifficultyMultiplier,
                        score.CampaignScorePointsMainUnitsDeadMultiplier,
                        score.CampaignScorePointsStaminaMultiplier,
                        score.PvpScorePointsDifficultyMultiplier,
                        score.ScorePointsEnemyPowerTable ?? [],
                        score.GuildBossScorePointsDamageTableByRarity is { } table
                            ? new SortedDictionary<string, IReadOnlyList<int>>(table.ToDictionary(), StringComparer.Ordinal)
                            : new SortedDictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal)),
                    milestones,
                    source.QuestId is { Length: > 0 } questId ? ReadHreMissions(id, questId, sources.QuestGroups, options) : [],
                    ReadHreLeaderboard(id, number, sources),
                    ReadHreChestShop(id, number, sources),
                    ohSoClose,
                    source.TrackingEventNumber,
                    ReadHreChains(id, number, source.QuestGroups ?? [], sources.QuestGroups, options),
                    ReadHreBattlePass(id, source.QuestGroups ?? [], sources.QuestGroups));
            })
            .OrderBy(hre => hre.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private static GameCatalogHreMission[] ReadHreMissions(
        string id,
        string questId,
        IReadOnlyDictionary<string, JsonElement> questGroups,
        JsonSerializerOptions options)
    {
        var groupKey = questId.Split('_')[0];
        var quests = HreGroupQuests(id, groupKey, questGroups, options)
            .ToDictionary(quest => quest.Name, StringComparer.Ordinal);
        return WalkHreChain(id, groupKey, questId, quests, markBonus: true);
    }

    // A quest group's quests, deserialized; fails naming the group when it is missing.
    private static IReadOnlyList<DatamineHreQuest> HreGroupQuests(
        string id,
        string groupKey,
        IReadOnlyDictionary<string, JsonElement> questGroups,
        JsonSerializerOptions options) =>
        questGroups.TryGetValue(groupKey, out var group)
            && group.Deserialize<DatamineHreQuestGroup>(options)?.Quests is { } quests
                ? quests
                : throw HreError(id, $"quest group '{groupKey}' is missing.");

    // The missions from `head` along successorQuests. With markBonus the last mission of a chain longer than one is
    // the bonus (the pre-1.45 single chain); 1.45 chains have no bonus mission.
    private static GameCatalogHreMission[] WalkHreChain(
        string id,
        string groupKey,
        string head,
        Dictionary<string, DatamineHreQuest> quests,
        bool markBonus)
    {
        var missions = new List<GameCatalogHreMission>();
        for (var name = head; name is not null;)
        {
            if (!quests.TryGetValue(name, out var quest) || missions.Any(mission => mission.Id == name))
            {
                throw HreError(id, $"quest '{name}' is missing from '{groupKey}' or repeats in the chain.");
            }

            var rewards = quest.Rewards ?? [];
            var next = quest.SuccessorQuests is [var successor] ? successor : null;
            missions.Add(new GameCatalogHreMission(
                missions.Count + 1,
                quest.Name,
                markBonus && next is null && missions.Count > 0,
                rewards.Select(reward => HreRewardAmount(id, reward, "hreCurrency")).Sum() ?? 0,
                rewards,
                (quest.Tasks ?? []).Select(task => new GameCatalogHreMissionTask(
                    task.Name,
                    task.Target,
                    new SortedDictionary<string, string>(task.TaskParameters?.ToDictionary() ?? [], StringComparer.Ordinal),
                    string.IsNullOrEmpty(task.LocaKey) ? null : task.LocaKey)).ToArray()));
            name = next;
        }

        if (missions.Any(mission => mission.Tasks.Count == 0 || mission.Tasks.Any(task => task.Target <= 0)))
        {
            throw HreError(id, "every mission needs tasks with a positive target.");
        }

        return [.. missions];
    }

    // Each quest's rewards of a group, read without its tasks (Battle Pass task parameters hold lists).
    private static IEnumerable<string[]> HreGroupRewards(
        string id,
        string groupKey,
        IReadOnlyDictionary<string, JsonElement> questGroups) =>
        questGroups.TryGetValue(groupKey, out var group)
            && group.ValueKind == JsonValueKind.Object
            && group.TryGetProperty("quests", out var quests)
            && quests.ValueKind == JsonValueKind.Array
                ? quests.EnumerateArray().Select(quest => quest.TryGetProperty("rewards", out var rewards) && rewards.ValueKind == JsonValueKind.Array
                    ? rewards.EnumerateArray().Select(reward => reward.GetString() ?? "").ToArray()
                    : [])
                : throw HreError(id, $"quest group '{groupKey}' is missing.");

    private static bool IsBattlePassGroup(string groupName) =>
        groupName.StartsWith("battlepass", StringComparison.Ordinal);

    // The event's own quests (hre<N>_) of each non-Battle Pass group it lists, as chains: a chain starts at a quest no
    // other quest of the event names as a successor. Chains keep questGroups order, then the head's sortPriority
    // (highest first), then its name. A quest with more than one successor, or one no chain reaches (a cycle), fails
    // the event rather than drop missions.
    private static GameCatalogHreChain[] ReadHreChains(
        string id,
        int number,
        IReadOnlyList<DatamineHreQuestGroupRef> groupRefs,
        IReadOnlyDictionary<string, JsonElement> questGroups,
        JsonSerializerOptions options)
    {
        var prefix = $"hre{number.ToString(CultureInfo.InvariantCulture)}_";
        return groupRefs
            .Where(groupRef => !IsBattlePassGroup(groupRef.GroupName))
            .SelectMany(groupRef =>
            {
                var own = HreGroupQuests(id, groupRef.GroupName, questGroups, options)
                    .Where(quest => quest.Name.StartsWith(prefix, StringComparison.Ordinal))
                    .ToArray();
                var byName = own.ToDictionary(quest => quest.Name, StringComparer.Ordinal);
                if (own.FirstOrDefault(quest => quest.SuccessorQuests is { Count: > 1 }) is { } fork)
                {
                    throw HreError(id, $"quest '{fork.Name}' in '{groupRef.GroupName}' has more than one successor.");
                }

                var successors = own.SelectMany(quest => quest.SuccessorQuests ?? []).ToHashSet(StringComparer.Ordinal);
                var chains = own
                    .Where(quest => !successors.Contains(quest.Name))
                    .OrderByDescending(quest => quest.SortPriority)
                    .ThenBy(quest => quest.Name, StringComparer.Ordinal)
                    .Select(head =>
                    {
                        var chainId = head.Name[prefix.Length..];
                        chainId = chainId.EndsWith("_q1", StringComparison.Ordinal) ? chainId[..^3] : chainId;
                        return new GameCatalogHreChain(
                            chainId,
                            groupRef.GroupName,
                            groupRef.Category ?? "",
                            groupRef.GroupName.Contains("premium", StringComparison.Ordinal),
                            WalkHreChain(id, groupRef.GroupName, head.Name, byName, markBonus: false));
                    })
                    .ToArray();
                var reached = chains.SelectMany(chain => chain.Missions).Select(mission => mission.Id).ToHashSet(StringComparer.Ordinal);
                if (own.FirstOrDefault(quest => !reached.Contains(quest.Name)) is { } stray)
                {
                    throw HreError(id, $"quest '{stray.Name}' in '{groupRef.GroupName}' is on no chain (a cycle).");
                }

                return chains;
            })
            .ToArray();
    }

    // The hreCurrency the Battle Pass groups the event lists pay: the distinct amounts of the daily group's quests and
    // the largest amount of a weekly premium quest.
    private static GameCatalogHreBattlePass ReadHreBattlePass(
        string id,
        IReadOnlyList<DatamineHreQuestGroupRef> groupRefs,
        IReadOnlyDictionary<string, JsonElement> questGroups)
    {
        int[] Amounts(Func<string, bool> pick) => groupRefs
            .Where(groupRef => IsBattlePassGroup(groupRef.GroupName) && pick(groupRef.GroupName))
            .SelectMany(groupRef => HreGroupRewards(id, groupRef.GroupName, questGroups))
            .Select(rewards => rewards.Select(reward => HreRewardAmount(id, reward, "hreCurrency")).Sum() ?? 0)
            .Where(amount => amount > 0)
            .ToArray();

        var weekly = Amounts(name => name.Contains("weekly_premium", StringComparison.Ordinal));
        return new GameCatalogHreBattlePass(
            [.. Amounts(name => name.Contains("daily", StringComparison.Ordinal)).Distinct().Order()],
            weekly.Length == 0 ? 0 : weekly.Max());
    }

    private static GameCatalogHreLeaderboard ReadHreLeaderboard(string id, int number, DatamineHreSources sources)
    {
        var key = number == 1 ? HreLeaderboardPrefix : $"{HreLeaderboardPrefix}_{number.ToString(CultureInfo.InvariantCulture)}";
        if (!sources.Leaderboards.Leaderboards.TryGetValue(key, out var leaderboard)
            || leaderboard.PositionRewards is not { Count: > 0 } daily
            || leaderboard.RewardSchedules is not { Count: > 0 } schedules)
        {
            throw HreError(id, $"leaderboard '{key}' is missing or has no position rewards and schedules.");
        }

        return new GameCatalogHreLeaderboard(
            key,
            daily.Select(reward => new GameCatalogHreDailyReward(
                reward.Position,
                HreRewardAmount(id, reward.RewardId, "hreCurrency") ?? throw HreError(id, $"daily reward '{reward.RewardId}' is not hreCurrency:N."))).ToArray(),
            schedules.Select(schedule => new GameCatalogHrePhase(
                schedule.EndOffset?.Days,
                schedule.RewardTiers.Select(tier =>
                {
                    var rewards = HreChestRewards(id, tier.RewardId, sources.Chests);
                    return new GameCatalogHrePhaseChest(
                        tier.PositionAbsolute,
                        tier.RewardId,
                        rewards.Select(reward => HreRewardAmount(id, reward, "hreCurrency")).Sum() ?? 0,
                        rewards.Select(reward => HreRewardRange(id, reward, "hreShards")?.Min).Sum() ?? 0);
                }).ToArray())).ToArray());
    }

    private static GameCatalogHreChest[] ReadHreChestShop(string id, int number, DatamineHreSources sources)
    {
        var chests = sources.Products
            .Select(pair => pair.Value)
            .Where(product => product.ValueKind == JsonValueKind.Object
                && product.TryGetProperty("chestId", out var chestId)
                && chestId.GetString()?.StartsWith(HreChestPrefix, StringComparison.Ordinal) == true)
            .Select(product => (Product: product, ChestId: product.GetProperty("chestId").GetString()!))
            .ToArray();

        // Since 1.45 each event has its own numbered chests (hre_progress_chest_<event>_<NN>); before, all events
        // shared one unnumbered set (hre_progress_chest_<NN>).
        var eventPrefix = $"{HreChestPrefix}{number.ToString(CultureInfo.InvariantCulture)}_";
        var numbered = chests.Where(chest => chest.ChestId[HreChestPrefix.Length..].Contains('_', StringComparison.Ordinal)).ToArray();
        var own = numbered.Length > 0
            ? numbered.Where(chest => chest.ChestId.StartsWith(eventPrefix, StringComparison.Ordinal)).ToArray()
            : chests;
        if (own.Length == 0)
        {
            throw HreError(id, $"it has no {eventPrefix}* chests in the chest shop.");
        }

        // An event slot the game isn't running prices every chest at 0 (1.45 ships slot 2 that way): no shop to serve.
        if (own.All(chest => HreChestCost(chest.Product) == 0))
        {
            return [];
        }

        return own
            .Select(chest =>
            {
                var (product, chestId) = chest;
                if (HreChestCost(product) is not { } price || price <= 0)
                {
                    throw HreError(id, $"chest '{chestId}' must cost a positive hreCurrency amount.");
                }

                // The last chests of a 1.45 event pay Mythic XP and orbs instead of shards.
                var rewards = HreChestRewards(id, chestId, sources.Chests);
                var shards = rewards
                    .Select(reward => HreRewardRange(id, reward, "hreShards"))
                    .SingleOrDefault(range => range is not null)
                    ?? (0, 0);
                return new GameCatalogHreChest(chestId, price, shards.Min, shards.Max, rewards);
            })
            .OrderBy(chest => chest.ChestId, StringComparer.Ordinal)
            .ToArray();
    }

    // A chest product's hreCurrency cost, or null when it isn't priced in hreCurrency.
    private static int? HreChestCost(JsonElement product) =>
        product.TryGetProperty("cost", out var cost)
            && cost.TryGetProperty("type", out var type) && type.GetString() == "hreCurrency"
            && cost.TryGetProperty("amount", out var amount) && amount.TryGetInt32(out var price)
                ? price
                : null;

    private static string[] HreChestRewards(string id, string chestId, IReadOnlyDictionary<string, JsonElement> chests)
    {
        if (!chests.TryGetValue(chestId, out var chest) || chest.ValueKind != JsonValueKind.Array)
        {
            throw HreError(id, $"chest '{chestId}' is missing from chests.json.");
        }

        return chest.EnumerateArray()
            .Where(entry => entry.TryGetProperty("rewards", out _))
            .SelectMany(entry => entry.GetProperty("rewards").EnumerateArray().Select(reward => reward.GetString() ?? ""))
            .ToArray();
    }

    // The amount of a "type:N" reward of the given type, or null for any other reward.
    private static int? HreRewardAmount(string id, string reward, string type) =>
        HreRewardRange(id, reward, type) is { } range
            ? range.Min == range.Max ? range.Min : throw HreError(id, $"reward '{reward}' must be a fixed amount.")
            : null;

    // The range of a "type:N" or "type:N-M" reward of the given type, or null for any other reward.
    private static (int Min, int Max)? HreRewardRange(string id, string reward, string type)
    {
        var parts = reward.Split(':');
        if (parts.Length != 2 || parts[0] != type)
        {
            return null;
        }

        var bounds = parts[1].Split('-');
        return bounds.Length is 1 or 2
            && int.TryParse(bounds[0], NumberStyles.None, CultureInfo.InvariantCulture, out var min)
            && int.TryParse(bounds[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var max)
            && min > 0 && max >= min
                ? (min, max)
                : throw HreError(id, $"reward '{reward}' is not {type}:N or {type}:N-M.");
    }

    private static InvalidOperationException HreError(string id, string message) =>
        new($"Dataset '{GameCatalogDatasets.Hre}' event '{id}': {message}");
}
