using System.Text.Json;
using TacticusPlanner.Domain.UserSettings;

namespace TacticusPlanner.Api.Features.V1Import;

/// <param name="XpPerDay">V1's books per day as XP; null when V1 has none typed.</param>
/// <param name="Calculator">V1's answers about where the books come from; null when they are all still V1's
/// defaults.</param>
/// <param name="BookRarity">The XP book V1 counts in; the only thing the player set when both others are null.</param>
public sealed record V1XpIncome(int? XpPerDay, XpIncomeCalculator? Calculator, string BookRarity);

/// <summary>Reads V1 <c>xpIncome</c>. V1 counts books of the player's chosen rarity where V2 stores XP.</summary>
internal static class V1XpIncomeReader
{
    private const int LegendaryRarity = 4;

    /// <summary>XP per book by V1 rarity number, Common to Mythic.</summary>
    private static readonly int[] XpPerBook = [20, 100, 500, 2_500, 12_500, 62_500];

    /// <summary>What V1 saves for a player who never opened its XP income page.</summary>
    private static readonly XpIncomeCalculator Untouched = new()
    {
        ArenaLeague = XpArenaLeague.HonorGuard,
        LoopsRaids = false,
        RaidClearRarity = XpRaidRarity.Epic,
        ExtraRaidBosses = 0,
        RaidLoops = 1,
        ExtraBossesAfterLoops = 0,
        BuysBooksFromRogueTrader = false,
        HasBlueStarMow = false,
        IncursionLevel = XpIncursionLevel.Legendary12,
        OnslaughtsMythicWinged = false,
        EliteEnergyPerDay = 0,
        NonEliteEnergyPerDay = 0,
        CrusadeBooksPerWeek = 0,
        OtherXpPerWeek = 0,
    };

    /// <summary>The V1 XP income, or null when the profile has none or the player never set it.</summary>
    internal static V1XpIncome? Read(JsonElement? xpIncome)
    {
        if (xpIncome is not { ValueKind: JsonValueKind.Object } source)
            return null;

        var rarity = (int)ReadNumber(source, "defaultCodexToUse", LegendaryRarity, 0, XpPerBook.Length - 1);
        var xpPerBook = XpPerBook[rarity];
        var calculator = new XpIncomeCalculator
        {
            ArenaLeague = ReadNumber(source, "arenaLeague", 0, 0, 2) switch
            {
                1 => XpArenaLeague.Captain,
                2 => XpArenaLeague.ChapterMaster,
                _ => XpArenaLeague.HonorGuard,
            },
            LoopsRaids = ReadYes(source, "loopsRaids"),
            RaidClearRarity = (XpRaidRarity)ReadNumber(
                source, "clearRarity", (int)Untouched.RaidClearRarity, 0, (int)XpRaidRarity.Mythic),
            ExtraRaidBosses = (int)ReadNumber(source, "additionalBosses", 0, 0, XpIncomeCalculator.MaxExtraRaidBosses),
            RaidLoops = (int)ReadNumber(source, "raidLoops", Untouched.RaidLoops, 0, XpIncomeCalculator.MaxRaidLoops),
            ExtraBossesAfterLoops = (int)ReadNumber(
                source, "extraBossesAfterLoop", 0, 0, XpIncomeCalculator.MaxExtraRaidBosses),
            BuysBooksFromRogueTrader = ReadYes(source, "useATForCodices"),
            HasBlueStarMow = ReadYes(source, "hasBlueStarMoW"),
            IncursionLevel = ReadText(source, "incursionLegendaryLevel") switch
            {
                "L10" => XpIncursionLevel.Legendary10,
                "M" => XpIncursionLevel.Mythic,
                _ => XpIncursionLevel.Legendary12,
            },
            OnslaughtsMythicWinged =
                source.TryGetProperty("onslaughtMythicWinged", out var winged) && winged.ValueKind == JsonValueKind.True,
            EliteEnergyPerDay = (int)ReadNumber(source, "eliteEnergyPerDay", 0, 0, XpIncomeCalculator.MaxEnergyPerDay),
            NonEliteEnergyPerDay = (int)ReadNumber(
                source, "nonEliteEnergyPerDay", 0, 0, XpIncomeCalculator.MaxEnergyPerDay),
            CrusadeBooksPerWeek = 0,
            OtherXpPerWeek = ToXp(ReadNumber(source, "additionalCodicesPerWeek", 0, 0, UserSettingsData.MaxXpPerDay)),
        };
        var xpPerDay = ToXp(ReadNumber(source, "manualCodicesPerDay", 0, 0, UserSettingsData.MaxXpPerDay));

        return xpPerDay == 0 && calculator == Untouched && rarity == LegendaryRarity
            ? null
            : new V1XpIncome(
                xpPerDay == 0 ? null : xpPerDay,
                calculator == Untouched ? null : calculator,
                Enum.GetName((XpRaidRarity)rarity)!);

        int ToXp(double books) => (int)Math.Min(Math.Round(books * xpPerBook), UserSettingsData.MaxXpPerDay);
    }

    private static double ReadNumber(JsonElement source, string name, double fallback, double min, double max) =>
        source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out var number)
            ? Math.Clamp(number, min, max)
            : fallback;

    private static string? ReadText(JsonElement source, string name) =>
        source.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool ReadYes(JsonElement source, string name) => ReadText(source, name) == "yes";
}
