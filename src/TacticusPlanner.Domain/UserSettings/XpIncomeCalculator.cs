namespace TacticusPlanner.Domain.UserSettings;

/// <summary>The Arena league whose weekly crates hold XP books. Stored by name.</summary>
public enum XpArenaLeague
{
    None,
    HonorGuard,
    Captain,
    ChapterMaster,
}

/// <summary>A Guild Raid boss tier. Stored by name.</summary>
public enum XpRaidRarity
{
    Common,
    Uncommon,
    Rare,
    Epic,
    Legendary,
    Mythic,
}

/// <summary>The Incursion level a player farms with a blue-star Machine of War. Stored by name.</summary>
public enum XpIncursionLevel
{
    Legendary10,
    Legendary12,
    Mythic,
}

/// <summary>A player's answers in the XP income calculator. The API only stores them; the client works out the XP they
/// add up to, because part of it depends on the roster.</summary>
public sealed record XpIncomeCalculator
{
    public const int MaxRaidLoops = 50;
    public const int MaxExtraRaidBosses = 6;
    public const int MaxCrusadeBooksPerWeek = 4;
    public const int MaxEnergyPerDay = 960;

    public required XpArenaLeague ArenaLeague { get; init; }

    /// <summary>The guild loops the raid (<see cref="RaidLoops"/>); otherwise it clears once, up to
    /// <see cref="RaidClearRarity"/>.</summary>
    public required bool LoopsRaids { get; init; }

    /// <summary>The highest boss tier the guild clears in a season when it doesn't loop.</summary>
    public required XpRaidRarity RaidClearRarity { get; init; }

    /// <summary>Bosses beaten above <see cref="RaidClearRarity"/>.</summary>
    public required int ExtraRaidBosses { get; init; }

    /// <summary>Full loops in a season after the first clear.</summary>
    public required int RaidLoops { get; init; }

    /// <summary>Bosses beaten after the last full loop.</summary>
    public required int ExtraBossesAfterLoops { get; init; }

    /// <summary>The player spends Rogue Trader currency on XP books. The answers below, up to the energy ones, count
    /// only then.</summary>
    public required bool BuysBooksFromRogueTrader { get; init; }

    public required bool HasBlueStarMow { get; init; }

    public required XpIncursionLevel IncursionLevel { get; init; }

    /// <summary>The player farms Onslaught with a character that can't gain more stars.</summary>
    public required bool OnslaughtsMythicWinged { get; init; }

    /// <summary>Daily energy spent on Elite battles of characters whose shards become currency.</summary>
    public required int EliteEnergyPerDay { get; init; }

    public required int NonEliteEnergyPerDay { get; init; }

    /// <summary>Mythic books bought in the Crusade shop on weekends.</summary>
    public required int CrusadeBooksPerWeek { get; init; }

    /// <summary>XP a week from anything the calculator doesn't ask about.</summary>
    public required int OtherXpPerWeek { get; init; }
}
