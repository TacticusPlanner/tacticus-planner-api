using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Guilds;

namespace TacticusPlanner.Domain.GuildRaids;

/// <summary>
/// The Guild Raid settings a guild's confirmed leaders set for everyone, stored as one JSON object on
/// <see cref="Guild.RaidSettings"/>: what each role may read of the raid hits, each role's first page and hidden
/// pages, what the summary hides below Whole guild, and the default filters. A guild with nothing stored, and a role
/// missing from a map, read the defaults.
/// </summary>
/// <remarks>
/// The per-role values are maps keyed by <see cref="GuildRole"/>, so a new in-game role needs no migration. Leaders and
/// Co-Leaders always read the whole guild and see every page, so the access and hidden-page maps hold Officers and
/// Members only. The enums are stored by name.
/// </remarks>
public sealed record GuildRaidSettings
{
    /// <summary>Nothing stored.</summary>
    public static readonly GuildRaidSettings Default = new();

    /// <summary>Increased on every save of the settings (not of <see cref="Access"/>); 0 until the first save. The
    /// guild row's own revision is not used, so a roster sync never makes a settings save fail.</summary>
    public long Revision { get; init; }

    /// <summary>When the settings were saved last; <see langword="null"/> before the first save.</summary>
    public DateTimeOffset? UpdatedAt { get; init; }

    /// <summary>The guild player who saved the settings last. Not a foreign key: a removed player reads as nobody.</summary>
    public Guid? UpdatedByPlayerId { get; init; }

    /// <summary>What Officers and Members may read of the raid hits. Saved on its own, last write wins.</summary>
    public IReadOnlyDictionary<GuildRole, GuildRaidAccessLevel> Access { get; init; } =
        new Dictionary<GuildRole, GuildRaidAccessLevel>();

    /// <summary>The page each role lands on.</summary>
    public IReadOnlyDictionary<GuildRole, GuildRaidPage> FirstPage { get; init; } = new Dictionary<GuildRole, GuildRaidPage>();

    /// <summary>The pages Officers and Members do not see; empty when they see every page. A page added later is
    /// shown until a leader hides it.</summary>
    public IReadOnlyDictionary<GuildRole, IReadOnlyList<GuildRaidPage>> HiddenPages { get; init; } =
        new Dictionary<GuildRole, IReadOnlyList<GuildRaidPage>>();

    /// <summary>Below Whole guild, a team shows on others' top hits, and in the team breakdown at every level, once at
    /// least this many players used it on an encounter; 1 shows every team.</summary>
    public int TeamMinimumPlayers { get; init; } = 3;

    /// <summary>Whether callers below Whole guild with a confirmed claim see the names on others' top hits.</summary>
    public bool ShowNames { get; init; }

    /// <summary>The default boss × rarity pairs; <see langword="null"/> for the automatic pick, never empty.</summary>
    public IReadOnlyList<GuildRaidSettingsBossPick>? FilterBosses { get; init; }

    public GuildRaidEncounterFilter FilterEncounters { get; init; } = GuildRaidEncounterFilter.All;

    public GuildRaidDamageFilter FilterDamage { get; init; } = GuildRaidDamageFilter.Battle;

    public GuildRaidKillsFilter FilterKills { get; init; } = GuildRaidKillsFilter.Exclude;

    /// <summary>The guild's tokens expectations; a document stored before they existed reads the defaults.</summary>
    public GuildRaidTokensSettings Tokens { get; init; } = GuildRaidTokensSettings.Default;

    /// <summary>What a role may read: the stored level, else Whole guild for Officers and Own and aggregates for
    /// Members. Leaders and Co-Leaders always read the whole guild.</summary>
    public GuildRaidAccessLevel AccessOf(GuildRole role) =>
        IsLeader(role) ? GuildRaidAccessLevel.WholeGuild
        : Access.TryGetValue(role, out var level) ? level
        : role == GuildRole.Officer ? GuildRaidAccessLevel.WholeGuild : GuildRaidAccessLevel.OwnAndAggregates;

    /// <summary>The stored first page, else the guild Overview for Officers and up and Your overview for Members.</summary>
    public GuildRaidPage FirstPageOf(GuildRole role) =>
        FirstPage.TryGetValue(role, out var page) ? page
        : role == GuildRole.Member ? GuildRaidPage.YourOverview : GuildRaidPage.Overview;

    /// <summary>The stored hidden pages, else none for Officers and the guild Overview for Members. Leaders and
    /// Co-Leaders see every page.</summary>
    public IReadOnlyList<GuildRaidPage> HiddenPagesOf(GuildRole role) =>
        IsLeader(role) ? []
        : HiddenPages.TryGetValue(role, out var pages) ? pages
        : role == GuildRole.Member ? [GuildRaidPage.Overview] : [];

    private static bool IsLeader(GuildRole role) => role is GuildRole.Leader or GuildRole.CoLeader;
}

/// <summary>One default boss × rarity pair: the main boss's unit set and a difficulty.</summary>
public sealed record GuildRaidSettingsBossPick(string BossId, GuildRaidDifficulty Difficulty);
