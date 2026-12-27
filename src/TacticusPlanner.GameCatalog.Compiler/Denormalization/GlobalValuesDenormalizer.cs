using System.Globalization;
using System.Text.Json;
using TacticusPlanner.GameCatalog.Models;

namespace TacticusPlanner.GameCatalog.Denormalization;

internal static partial class GameCatalogDenormalizer
{
    /// <summary>Raw path of the datamine file most global-values fields are read from.</summary>
    public const string DatamineGlobalValuesPath = "gameconfig/globalValues.json";

    /// <summary>Raw path of the datamine player rules: the energy cap at each Power Level.</summary>
    public const string DataminePlayerPath = "gameconfig/player.json";

    /// <summary>Raw path of the datamine Guild Raid rules: the damage that reaches each battle-end tier.</summary>
    public const string DatamineGuildBossPath = "gameconfig/battles/guildBoss.json";

    /// <summary>Raw path of the datamine list of energy-shop product ids, in purchase order.</summary>
    public const string DatamineStaminaShopTiersPath = "gameconfig/shop/staminaShopTiers.json";

    /// <summary>
    /// Builds the single global-values record from the datamine <c>globalValues.json</c>, the energy cap of each Power
    /// Level (<c>player.json</c> <c>powerLevelsConfig</c>, positive and never falling), the Guild Raid damage tiers of
    /// each Power Level (<c>guildBoss.json</c> <c>battleEndTiers</c>) and the energy shop ladder
    /// (<c>staminaShopTiers.json</c> product ids resolved in <c>products.json</c>). Every stamina and team-size value
    /// must be positive, the team sizes ordered, and both battle-fatigue chances 0-100; each tier's product must give
    /// <c>stamina:N</c> (and optionally <c>raidTicket:N</c>) for a gem cost.
    /// </summary>
    /// <exception cref="InvalidOperationException">A value is missing or out of range, or a tier is unmappable.</exception>
    public static IReadOnlyList<GameCatalogGlobalValues> ReadDatamineGlobalValues(
        DatamineGlobalValues values,
        DataminePlayer player,
        DatamineGuildBoss guildBoss,
        IReadOnlyList<string> staminaShopTiers,
        IReadOnlyDictionary<string, JsonElement> products)
    {
        int Positive(int? value, string name) => value is > 0
            ? value.Value
            : throw Invalid($"'{name}' must be positive; found {Describe(value)}.");

        int Percent(int? value, string name) => value is >= 0 and <= 100
            ? value.Value
            : throw Invalid($"'{name}' must be 0-100; found {Describe(value)}.");

        var minUnits = Positive(values.MinUnitsNeededForBattle, "minUnitsNeededForBattle");
        var maxUnits = Positive(values.MaxUnitsPossibleForBattle, "maxUnitsPossibleForBattle");
        if (maxUnits < minUnits)
        {
            throw Invalid($"'maxUnitsPossibleForBattle' {maxUnits} is below 'minUnitsNeededForBattle' {minUnits}.");
        }

        var record = new GameCatalogGlobalValues(
            Positive(values.MaxStamina, "maxStamina"),
            Positive(values.StaminaRegenerationTime, "staminaRegenerationTime"),
            Positive(values.StaminaRegenerationAmount, "staminaRegenerationAmount"),
            Positive(values.WavesMaxStamina, "wavesMaxStamina"),
            Positive(values.WavesStaminaRegenerationTime, "wavesStaminaRegenerationTime"),
            Positive(values.WavesStaminaRegenerationAmount, "wavesStaminaRegenerationAmount"),
            Positive(values.CampaignLevelMaxStamina, "campaignLevelMaxStamina"),
            Positive(values.CampaignLevelStaminaRegenerationTime, "campaignLevelStaminaRegenerationTime"),
            Positive(values.CampaignLevelStaminaRegenerationAmount, "campaignLevelStaminaRegenerationAmount"),
            minUnits,
            maxUnits,
            values.TerrifyingBonus ?? throw Invalid("'terrifyingBonus' is missing."),
            Percent(values.BattleFatigueFleeChance, "battleFatigueFleeChance"),
            Percent(values.BattleFatigueFleeChanceOverkill, "battleFatigueFleeChanceOverkill"),
            values.TraitVariables is { Count: > 0 } traitVariables
                ? new SortedDictionary<string, JsonElement>(traitVariables, StringComparer.Ordinal)
                : throw Invalid("'traitVariables' is missing or empty."),
            staminaShopTiers.Count > 0
                ? staminaShopTiers.Select(productId => ReadStaminaShopTier(productId, products)).ToArray()
                : throw Invalid("the stamina shop has no tiers."),
            Positive(values.PowerLevelNeededToUnlockEliteCampaign?.PowerLevel, "powerLevelNeededToUnlockEliteCampaign.PowerLevel"),
            ReadEnergyCaps(player),
            ReadGuildRaidDamageTiers(guildBoss));

        return [record];
    }

    private static int[] ReadEnergyCaps(DataminePlayer player)
    {
        var caps = (player.PowerLevelsConfig ?? []).Select(level => level.MaxStamina ?? 0).ToArray();
        for (var index = 0; index < caps.Length; index++)
        {
            if (caps[index] <= 0 || (index > 0 && caps[index] < caps[index - 1]))
            {
                throw Invalid($"the energy cap of Power Level {index + 1} must be positive and not below the level before; found {caps[index]}.");
            }
        }

        return caps.Length > 0 ? caps : throw Invalid("'powerLevelsConfig' has no levels.");
    }

    // The game lists ranges of Power Levels; the served list has one entry per level, so the ranges must follow each
    // other from level 1 with no gap.
    private static int[][] ReadGuildRaidDamageTiers(DatamineGuildBoss guildBoss)
    {
        var byPowerLevel = new List<int[]>();
        foreach (var tier in guildBoss.BattleEndTiers?.Tiers ?? [])
        {
            var first = byPowerLevel.Count + 1;
            var last = tier.Conditions?.MaxPowerLevel ?? 0;
            if ((tier.Conditions?.MinPowerLevel ?? 1) != first || last < first)
            {
                throw Invalid($"the Guild Raid damage tiers must cover every Power Level in order; none start at Power Level {first}.");
            }

            var damage = tier.DamageBrackets ?? [];
            if (damage is not [0, _, ..]
                || damage.Zip(damage.Skip(1)).Any(pair => pair.Second <= pair.First)
                || (byPowerLevel.Count > 0 && damage.Count != byPowerLevel[0].Length))
            {
                throw Invalid($"the Guild Raid damage tiers of Power Level {first} must rise from 0, with as many tiers as the level before.");
            }

            byPowerLevel.AddRange(Enumerable.Repeat(damage.ToArray(), last - first + 1));
        }

        return byPowerLevel.Count > 0 ? [.. byPowerLevel] : throw Invalid("'battleEndTiers' has no Guild Raid damage tiers.");
    }

    private static GameCatalogStaminaShopTier ReadStaminaShopTier(
        string productId,
        IReadOnlyDictionary<string, JsonElement> products)
    {
        if (!products.TryGetValue(productId, out var product)
            || !product.TryGetProperty("rewards", out var rewards)
            || rewards.ValueKind != JsonValueKind.Array
            || !product.TryGetProperty("cost", out var cost)
            || cost.ValueKind != JsonValueKind.Object
            || !cost.TryGetProperty("type", out var costType)
            || costType.GetString() != "gems"
            || !cost.TryGetProperty("amount", out var costAmount)
            || !costAmount.TryGetInt32(out var gems)
            || gems <= 0)
        {
            throw Invalid($"stamina shop tier '{productId}' must be a products.json product with rewards and a gem cost.");
        }

        var amounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var reward in rewards.EnumerateArray().Select(reward => reward.GetString() ?? ""))
        {
            var parts = reward.Split(':');
            if (parts is not [var type and ("stamina" or "raidTicket"), var amountText]
                || !int.TryParse(amountText, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
                || amount <= 0
                || !amounts.TryAdd(type, amount))
            {
                throw Invalid($"stamina shop tier '{productId}' has reward '{reward}'; only one stamina:N and one raidTicket:N are mapped.");
            }
        }

        return amounts.TryGetValue("stamina", out var stamina)
            ? new GameCatalogStaminaShopTier(productId, stamina, amounts.GetValueOrDefault("raidTicket"), gems)
            : throw Invalid($"stamina shop tier '{productId}' gives no stamina.");
    }

    private static InvalidOperationException Invalid(string message) =>
        new($"Dataset '{GameCatalogDatasets.GlobalValues}': {message}");

    private static string Describe(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "none";
}
