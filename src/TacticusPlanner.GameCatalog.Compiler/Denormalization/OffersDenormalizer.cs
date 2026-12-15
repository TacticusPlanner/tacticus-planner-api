using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.GameCatalog.Denormalization;

/// <summary>The datamine sources the offers dataset is read from.</summary>
internal sealed record DatamineOfferSources(
    IReadOnlyDictionary<string, JsonElement> RealMoneyProducts,
    GameCatalogBlackstonePrices Prices,
    IReadOnlyDictionary<string, JsonElement> Chests,
    IReadOnlyDictionary<string, JsonElement> DropTables,
    IReadOnlyDictionary<string, string> UnitBaseRarities,
    IReadOnlyList<GameCatalogUnlockShardCost> UnlockShardCosts,
    IReadOnlyList<DatamineLinearHeroEvent> QuestEvents,
    IReadOnlyList<JsonElement> BattlePasses,
    IReadOnlyDictionary<string, List<DatamineTieredProgressReward>> TieredProgressRewards);

/// <summary>
/// Builds the served <c>offers</c> dataset: every real-money product of the datamine with its rewards priced in
/// Blackstone by <see cref="OfferPricing"/>. A Quest Bundle's <c>lhe_bundle_bonus</c> and a battle pass's premium
/// tracks are expanded into the rewards they pay.
/// </summary>
internal static partial class GameCatalogDenormalizer
{
    public const string DatamineBattlePassPath = "gameconfig/liveEvents/battlePass.json";
    public const string DatamineDropTablesPath = "gameconfig/loot/dropTables.json";

    private const string QuestBundleBonus = "lhe_bundle_bonus";
    private const string BattlePassPremium = "battlePassPremium";
    private const string BattlePassExtraPremium = "battlePassExtraPremium";
    private const int QuestMedalsPerBattle = 3;

    public static IReadOnlyList<GameCatalogOffer> BuildOffers(DatamineOfferSources sources) => BuildOffers(sources, out _);

    /// <summary>Builds the offers and lists every reward type, nested in a chest or drop table or not, that no rule,
    /// chest or drop table prices (basis <c>unknown</c>).</summary>
    public static IReadOnlyList<GameCatalogOffer> BuildOffers(DatamineOfferSources sources, out IReadOnlyList<string> unknownRewardTypes)
    {
        var pricing = new OfferPricing(sources);
        var questsByNumber = sources.QuestEvents
            .Where(quest => quest.TrackingEventNumber is not null)
            .GroupBy(quest => quest.TrackingEventNumber!.Value)
            .ToDictionary(group => group.Key, group => group.First());
        var passTracksByNumber = ReadBattlePassTracks(sources.BattlePasses);

        IReadOnlyList<GameCatalogOffer> offers = [.. sources.RealMoneyProducts
            .Select(entry => BuildOffer(entry.Key, entry.Value, pricing, questsByNumber, passTracksByNumber, sources.TieredProgressRewards))
            .OrderBy(offer => offer.Category, StringComparer.Ordinal)
            .ThenBy(offer => offer.Id, StringComparer.Ordinal)];
        unknownRewardTypes = [.. pricing.UnknownTypes];
        return offers;
    }

    private static GameCatalogOffer BuildOffer(
        string id,
        JsonElement product,
        OfferPricing pricing,
        Dictionary<int, DatamineLinearHeroEvent> questsByNumber,
        Dictionary<int, (string? Premium, string? ExtraPremium)> passTracksByNumber,
        IReadOnlyDictionary<string, List<DatamineTieredProgressReward>> tieredProgressRewards)
    {
        InvalidOperationException Invalid(string message) =>
            new($"GameCatalog dataset '{GameCatalogDatasets.Offers}': product '{id}' {message}.");

        var category = product.TryGetProperty("category", out var categoryValue) && categoryValue.ValueKind == JsonValueKind.String
            ? categoryValue.GetString()!
            : throw Invalid("has no category");
        var price = product.TryGetProperty("price", out var priceValue) && priceValue.ValueKind == JsonValueKind.Number
            ? priceValue.GetInt32()
            : throw Invalid("has no price");
        var rawRewards = product.TryGetProperty("rewards", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(reward => reward.GetString() ?? string.Empty).ToArray()
            : [];

        var (eventKind, eventNumber, eventWeek) = OfferEvent(id, category);
        var rewards = new List<GameCatalogOfferReward>();
        // A few calendar products list a reward with amount 0: it pays nothing, so it is left out.
        foreach (var raw in rawRewards.Where(raw => !raw.EndsWith(":0", StringComparison.Ordinal)))
        {
            if (!ShopNormalization.TryParseRewardRange(raw, out var type, out var min, out var max))
            {
                throw Invalid($"has an unparseable reward '{raw}'");
            }

            var expanded = type switch
            {
                QuestBundleBonus when eventKind == GameCatalogOfferEventKinds.QuestEvent
                    && questsByNumber.TryGetValue(eventNumber!.Value, out var quest) => ExpandQuestBundleBonus(quest),
                BattlePassPremium when eventKind == GameCatalogOfferEventKinds.BattlePass
                    && passTracksByNumber.TryGetValue(eventNumber!.Value, out var tracks) && tracks.Premium is not null =>
                    ExpandTrack(tracks.Premium, tieredProgressRewards, Invalid),
                BattlePassExtraPremium when eventKind == GameCatalogOfferEventKinds.BattlePass
                    && passTracksByNumber.TryGetValue(eventNumber!.Value, out var tracks) && tracks.ExtraPremium is not null =>
                    ExpandTrack(tracks.ExtraPremium, tieredProgressRewards, Invalid),
                _ => null,
            };

            // An expansion that pays nothing (a quest without a bundle bonus, a track with no stage chests) keeps the
            // reward itself, priced by its own rule.
            if (expanded is null or { Length: 0 })
            {
                rewards.Add(PricedReward(pricing, type, min, max, via: null));
                continue;
            }

            rewards.AddRange(expanded.Select(reward => PricedReward(pricing, reward.Type, reward.Min, reward.Max, via: type)));
        }

        var value = rewards.Where(reward => reward.Bs is not null).Sum(reward => reward.Bs!.Value * (reward.Min + reward.Max) / 2.0);
        return new GameCatalogOffer(id, category, price, eventKind, eventNumber, eventWeek, rewards, Math.Round(value, 2));
    }

    private static GameCatalogOfferReward PricedReward(OfferPricing pricing, string type, int min, int max, string? via)
    {
        var (bs, basis) = pricing.Price(type);
        return new GameCatalogOfferReward(type, min, max, bs is null ? null : Math.Round(bs.Value, 4), basis, via, pricing.DropTableIcon(type));
    }

    /// <summary>The event an offer belongs to, read from its id: a Hero Release Event offer ends
    /// <c>_w&lt;week&gt;_&lt;number&gt;[_suffix]</c>, a Quest Bundle is <c>realMoneyProduct_lhe_adventure_bundle_&lt;number&gt;</c>,
    /// a battle pass <c>product_bp_&lt;number&gt;</c> (each optionally followed by a suffix).</summary>
    private static (string? Kind, int? Number, int? Week) OfferEvent(string id, string category)
    {
        if (category == "HRE Offers" && HreOfferPattern().Match(id) is { Success: true } hre)
        {
            return (GameCatalogOfferEventKinds.HeroReleaseEvent, Number(hre.Groups["number"].Value), Number(hre.Groups["week"].Value));
        }

        if (QuestBundlePattern().Match(id) is { Success: true } quest)
        {
            return (GameCatalogOfferEventKinds.QuestEvent, Number(quest.Groups["number"].Value), null);
        }

        if (BattlePassOfferPattern().Match(id) is { Success: true } pass)
        {
            return (GameCatalogOfferEventKinds.BattlePass, Number(pass.Groups["number"].Value), null);
        }

        return (null, null, null);

        static int Number(string value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
    }

    /// <summary>The featured hero's shards the bundle bonus pays when every battle is won with 3 medals.</summary>
    private static GameCatalogRewardRangeView[] ExpandQuestBundleBonus(DatamineLinearHeroEvent quest)
    {
        var battles = quest.Tiers.Sum(tier => tier.Battles.Count);
        return [.. (quest.OfferBundleBonus?.RewardsPerStar ?? [])
            .Select(reward => ShopNormalization.TryParseRewardRange(reward, out var type, out var min, out var max)
                ? new GameCatalogRewardRangeView(type, min * QuestMedalsPerBattle * battles, max * QuestMedalsPerBattle * battles)
                : throw new InvalidOperationException(
                    $"GameCatalog dataset '{GameCatalogDatasets.Offers}': quest '{quest.UnitId}' has an unparseable bundle bonus '{reward}'."))];
    }

    /// <summary>A battle pass track's rewards, summed per type in first-seen order (empty stages skipped).</summary>
    private static GameCatalogRewardRangeView[] ExpandTrack(
        string trackId,
        IReadOnlyDictionary<string, List<DatamineTieredProgressReward>> tieredProgressRewards,
        Func<string, InvalidOperationException> invalid)
    {
        if (!tieredProgressRewards.TryGetValue(trackId, out var stages))
        {
            throw invalid($"names battle pass track '{trackId}', which is not in tieredProgressRewards.json");
        }

        var totals = new List<(string Type, int Min, int Max)>();
        foreach (var stage in stages.Where(stage => !string.IsNullOrWhiteSpace(stage.ChestRewardId)))
        {
            if (!ShopNormalization.TryParseRewardRange(stage.ChestRewardId, out var type, out var min, out var max))
            {
                throw invalid($"has an unparseable battle pass reward '{stage.ChestRewardId}' in '{trackId}'");
            }

            var index = totals.FindIndex(total => total.Type == type);
            if (index < 0)
            {
                totals.Add((type, min, max));
            }
            else
            {
                totals[index] = (type, totals[index].Min + min, totals[index].Max + max);
            }
        }

        return [.. totals.Select(total => new GameCatalogRewardRangeView(total.Type, total.Min, total.Max))];
    }

    /// <summary>Each numbered battle pass's premium and extra premium track ids, by <c>trackingEventNumber</c>.</summary>
    private static Dictionary<int, (string? Premium, string? ExtraPremium)> ReadBattlePassTracks(IReadOnlyList<JsonElement> passes)
    {
        var tracks = new Dictionary<int, (string? Premium, string? ExtraPremium)>();
        foreach (var pass in passes)
        {
            if (!pass.TryGetProperty("trackingEventNumber", out var number) || number.ValueKind != JsonValueKind.Number
                || !pass.TryGetProperty("progressRewardDetails", out var details) || details.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            var ids = details.EnumerateArray()
                .Select(detail => detail.TryGetProperty("progressRewardId", out var id) ? id.GetString() : null)
                .OfType<string>()
                .ToArray();
            tracks[number.GetInt32()] = (
                ids.FirstOrDefault(id => id.EndsWith("_premium", StringComparison.Ordinal) && !id.EndsWith("_extra_premium", StringComparison.Ordinal)),
                ids.FirstOrDefault(id => id.EndsWith("_extra_premium", StringComparison.Ordinal)));
        }

        return tracks;
    }

    [GeneratedRegex(@"_w(?<week>\d+)_(?<number>\d+)(?:_[A-Za-z]+)?$")]
    private static partial Regex HreOfferPattern();

    [GeneratedRegex(@"^realMoneyProduct_lhe_adventure_bundle_(?<number>\d+)(?:_[A-Za-z]+)?$")]
    private static partial Regex QuestBundlePattern();

    [GeneratedRegex(@"^product_bp_(?<number>\d+)(?:_[A-Za-z_]+)?$")]
    private static partial Regex BattlePassOfferPattern();
}

/// <summary>
/// Prices a reward type in Blackstone per unit: the first curated rule whose pattern matches the whole type, else the
/// average contents of a chest, else the expected value of a drop table, else unpriced with basis <c>unknown</c>.
/// Prices are memoized; a chest or drop table that reaches itself again counts that branch as unpriced. A chest or drop
/// table none of whose entries has a price is itself <c>unpriced</c>. Every type that resolves to <c>unknown</c>, nested
/// in a chest or drop table or not, is kept in <see cref="UnknownTypes"/>.
/// </summary>
internal sealed class OfferPricing
{
    private const string UnlockShardPer = "unlockShard";

    private readonly (Regex Pattern, GameCatalogBlackstonePriceRule Rule)[] _rules;
    private readonly DatamineOfferSources _sources;
    private readonly Dictionary<string, int> _unlockShardsByRarity;
    private readonly Dictionary<string, (double? Bs, string Basis)> _memo = new(StringComparer.Ordinal);
    private readonly HashSet<string> _inProgress = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _unknownTypes = new(StringComparer.Ordinal);

    public OfferPricing(DatamineOfferSources sources)
    {
        _sources = sources;
        _rules = [.. sources.Prices.Rules.Select(rule => (new Regex($"^(?:{rule.Pattern})$", RegexOptions.CultureInvariant), rule))];
        _unlockShardsByRarity = sources.UnlockShardCosts.ToDictionary(cost => cost.Rarity, cost => cost.Shards, StringComparer.Ordinal);
    }

    /// <summary>The game's icon for a reward that is a drop table (its <c>icon</c>, a sprite name under the datamine's
    /// <c>droptables/</c>), else null.</summary>
    public string? DropTableIcon(string type) =>
        _sources.DropTables.TryGetValue(type, out var table)
        && table.ValueKind == JsonValueKind.Object
        && table.TryGetProperty("icon", out var icon)
        && icon.ValueKind == JsonValueKind.String
        && icon.GetString() is { Length: > 0 } name
            ? name
            : null;

    /// <summary>The types priced so far that no rule, chest or drop table prices (basis <c>unknown</c>).</summary>
    public IReadOnlyCollection<string> UnknownTypes => _unknownTypes;

    public (double? Bs, string Basis) Price(string type)
    {
        if (_memo.TryGetValue(type, out var known))
        {
            return known;
        }

        if (!_inProgress.Add(type))
        {
            return (null, GameCatalogOfferPriceBasis.Unknown);
        }

        var price = PriceUncached(type);
        _inProgress.Remove(type);
        if (price.Basis == GameCatalogOfferPriceBasis.Unknown)
        {
            _unknownTypes.Add(type);
        }

        _memo[type] = price;
        return price;
    }

    private (double? Bs, string Basis) PriceUncached(string type)
    {
        foreach (var (pattern, rule) in _rules)
        {
            var match = pattern.Match(type);
            if (!match.Success)
            {
                continue;
            }

            if (rule.Bs is null)
            {
                return (null, rule.Basis);
            }

            if (rule.Per != UnlockShardPer)
            {
                return (rule.Bs, rule.Basis);
            }

            var unit = match.Groups["unit"].Value;
            return _sources.UnitBaseRarities.TryGetValue(unit, out var rarity) && _unlockShardsByRarity.TryGetValue(rarity, out var shards)
                ? (rule.Bs * shards, rule.Basis)
                : (null, GameCatalogOfferPriceBasis.Unknown);
        }

        if (_sources.Chests.TryGetValue(type, out var chest) && chest.ValueKind == JsonValueKind.Array && chest.GetArrayLength() > 0)
        {
            var variants = chest.EnumerateArray().Select(ChestVariantValue).ToArray();
            return variants.Any(variant => variant.Priced)
                ? (variants.Average(variant => variant.Value), GameCatalogOfferPriceBasis.Chest)
                : (null, GameCatalogOfferPriceBasis.Unpriced);
        }

        if (_sources.DropTables.TryGetValue(type, out var table) && DropTableValue(table) is { } tableValue)
        {
            return tableValue.Priced
                ? (tableValue.Value, GameCatalogOfferPriceBasis.DropTable)
                : (null, GameCatalogOfferPriceBasis.Unpriced);
        }

        return (null, GameCatalogOfferPriceBasis.Unknown);
    }

    /// <summary>A chest variant's value, and whether any of its rewards has a price.</summary>
    private (double Value, bool Priced) ChestVariantValue(JsonElement variant)
    {
        if (!variant.TryGetProperty("rewards", out var rewards) || rewards.ValueKind != JsonValueKind.Array)
        {
            return (0, false);
        }

        var values = rewards.EnumerateArray().Select(reward => RewardStringValue(reward.GetString())).ToArray();
        return (values.Sum(value => value ?? 0), values.Any(value => value is not null));
    }

    /// <summary>A reward string's value; null when it doesn't parse or its type has no price.</summary>
    private double? RewardStringValue(string? raw) =>
        ShopNormalization.TryParseRewardRange(raw, out var type, out var min, out var max) && Price(type).Bs is { } bs
            ? bs * (min + max) / 2.0
            : null;

    /// <summary>A drop table's expected value, and whether any of its entries has a price; null for an empty table.</summary>
    private (double Value, bool Priced)? DropTableValue(JsonElement table)
    {
        if (!table.TryGetProperty("rewards", out var rewards) || rewards.ValueKind != JsonValueKind.Array || rewards.GetArrayLength() == 0)
        {
            return null;
        }

        var entries = rewards.EnumerateArray()
            .Select(entry =>
            {
                var type = entry.TryGetProperty("reward", out var reward) ? reward.GetString() ?? string.Empty : string.Empty;
                var min = entry.TryGetProperty("amountMin", out var amountMin) && amountMin.ValueKind == JsonValueKind.Number ? amountMin.GetDouble() : 1;
                var max = entry.TryGetProperty("amountMax", out var amountMax) && amountMax.ValueKind == JsonValueKind.Number ? amountMax.GetDouble() : min;
                var weight = entry.TryGetProperty("weight", out var weightValue) && weightValue.ValueKind == JsonValueKind.Number ? weightValue.GetDouble() : 1;
                var bs = Price(type).Bs;
                return (Value: (bs ?? 0) * (min + max) / 2.0, Weight: weight, Priced: bs is not null);
            })
            .ToArray();

        var priced = entries.Any(entry => entry.Priced);
        var kind = table.TryGetProperty("type", out var kindValue) ? kindValue.GetString() : null;
        switch (kind)
        {
            case "dropAll":
                return (entries.Sum(entry => entry.Value), priced);
            case "draft":
                return (entries.Max(entry => entry.Value), priced);
            default:
                var totalWeight = entries.Sum(entry => entry.Weight);
                return totalWeight > 0 ? (entries.Sum(entry => entry.Value * entry.Weight) / totalWeight, priced) : null;
        }
    }
}
