using TacticusPlanner.Domain.Common;
using TacticusPlanner.Domain.Profiles;
using Vogen;

namespace TacticusPlanner.Domain.GuildWars;

[ValueObject<Guid>]
public readonly partial struct GuildWarId : IGuidValueObject;

[ValueObject<Guid>]
public readonly partial struct GuildWarAttackId : IGuidValueObject;

/// <summary>
/// One Guild War as a profile played it (<c>guild-war-offense</c>): the season and battlefield level the player picked
/// and the attacks they logged. A profile has at most one current war (<see cref="EndedAt"/> null); starting the next
/// ends it and keeps it as history (design D4). Tokens used and deployed units are derived from the attacks (D7).
/// </summary>
public class GuildWar : BaseEntity<GuildWarId>, IRevisionedEntity
{
    /// <summary>Optimistic-concurrency counter for the season and level; attacks carry their own.</summary>
    public long Revision { get; set; }

    public ProfileId ProfileId { get; set; }

    /// <summary>The <c>guild-war</c> season id the player picked, e.g. <c>guildWarSeasonA</c> (design D5).</summary>
    public string SeasonId { get; set; } = string.Empty;

    /// <summary>The battlefield level the player picked, 0 to 5.</summary>
    public int BattlefieldLevel { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    /// <summary>When the next war was started; null for the current war.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    public List<GuildWarAttack> Attacks { get; set; } = [];

    /// <summary>The game's id of this war (the live event's <c>liveEventId</c>) once a Link sync matched it; null for a
    /// war only logged by hand (<c>link-sync</c>, "A Guild War section syncs the live war").</summary>
    [OutsideRevision]
    public string? GameWarId { get; set; }

    /// <summary>What the last Link sync said about this war; null when never synced. Written and read whole (jsonb),
    /// and outside the war's revision, so an editor the player has open does not go stale on every sync.</summary>
    [OutsideRevision]
    public GuildWarSync? Sync { get; set; }

    public virtual Profile? Profile { get; set; }

    public static GuildWar Start(ProfileId profileId, string seasonId, int battlefieldLevel, DateTimeOffset now) => new()
    {
        Id = GuildWarId.From(Guid.CreateVersion7()),
        ProfileId = profileId,
        SeasonId = seasonId,
        BattlefieldLevel = battlefieldLevel,
        StartedAt = now,
    };

    /// <summary>The attacks oldest first, the id as the tiebreak: the order every read serves.</summary>
    public IEnumerable<GuildWarAttack> OrderedAttacks() =>
        Attacks.OrderBy(attack => attack.AttackedAt).ThenBy(attack => attack.Id.Value);

    /// <summary>Every unit of every attack, each attack's characters then its MoW, in attack order (design D7).</summary>
    public IReadOnlyList<string> DeployedUnitIds() =>
        [.. OrderedAttacks().SelectMany(attack => attack.Lineup.UnitIds())];

    /// <summary>The tokens used as served: the attacks, or the synced count when the game file said more.</summary>
    public int TokensUsed() => Math.Max(Attacks.Count, Sync?.TokensUsed ?? 0);

    /// <summary>The deployed units as served: <see cref="DeployedUnitIds"/>, then the synced units no attack holds.</summary>
    public IReadOnlyList<string> ServedDeployedUnitIds()
    {
        var deployed = DeployedUnitIds();
        if (Sync?.UnitIds is not { Count: > 0 } synced)
            return deployed;
        var seen = deployed.ToHashSet(StringComparer.Ordinal);
        return [.. deployed, .. synced.Where(seen.Add)];
    }
}

/// <summary>The game file's view of a war at the last Link sync (<c>link-sync</c>, "A Guild War section syncs the live
/// war").</summary>
public sealed class GuildWarSync
{
    /// <summary>When the game ends the war.</summary>
    public DateTimeOffset EndsAt { get; set; }

    /// <summary>Tokens the file said were used.</summary>
    public int TokensUsed { get; set; }

    /// <summary>Units the file said were used (characters and MoWs).</summary>
    public List<string> UnitIds { get; set; } = [];

    /// <summary>When the sync wrote the war.</summary>
    public DateTimeOffset SyncedAt { get; set; }
}

/// <summary>
/// One attack of a war: the target, the rarity cap the server derived from it (design D6), the lineup as the player had
/// it (D8), and an optional result and enemy details. Lineup and enemy are read and written whole (jsonb).
/// </summary>
public class GuildWarAttack : BaseEntity<GuildWarAttackId>, IRevisionedEntity
{
    public long Revision { get; set; }

    public GuildWarId WarId { get; set; }

    /// <summary>The owning profile, denormalized from the war so the query filter needs no join.</summary>
    public ProfileId ProfileId { get; set; }

    public DateTimeOffset AttackedAt { get; set; }

    /// <summary>A zone id of the war's season.</summary>
    public string ZoneId { get; set; } = string.Empty;

    /// <summary>The defender slot, 0 to 4.</summary>
    public int Slot { get; set; }

    /// <summary>The slot's rarity cap at the war's battlefield level when the target was set.</summary>
    public GuildWarRarity RarityCap { get; set; }

    public GuildWarLineup Lineup { get; set; } = new();

    public GuildWarAttackResult? Result { get; set; }

    /// <summary>The lineup units the player lost, each a lineup unit once; null when not recorded, and only with a
    /// result.</summary>
    public List<string>? LostUnitIds { get; set; }

    /// <summary>The player's short note on the attack, at most <see cref="GuildWarValidation.MaxNotesLength"/>
    /// characters; null when none.</summary>
    public string? Notes { get; set; }

    public GuildWarEnemy? Enemy { get; set; }

    /// <summary>The earlier attack of the same war on the same defenders that this one continues ("Attack again"),
    /// or null. Cleared when that attack is deleted.</summary>
    public GuildWarAttackId? PreviousAttackId { get; set; }

    /// <summary>The attacked zone's row on the enemy battlefield, 0 (the Frontline trenches) to 4; null when not
    /// recorded. Set together with <see cref="Column"/>.</summary>
    public int? Row { get; set; }

    /// <summary>The attacked zone's column, 0 (left) to 2; null when not recorded.</summary>
    public int? Column { get; set; }

    /// <summary>Where a Link sync found this attack in the game file (its cleared slot or battle log entry), unique in
    /// the war; null for an attack only logged by hand. A sync updates the attack with the same key.</summary>
    public string? SourceKey { get; set; }

    /// <summary>Whether the lineup (and its lost units and time) came from the game file: a sync keeps such a lineup
    /// up to date, and never touches one the player logged or saved (any attack update clears this).</summary>
    public bool LineupFromSync { get; set; }

    public virtual GuildWar? War { get; set; }
}

/// <summary>The player's lineup: 1 to 5 characters and at most one MoW. Only an attack a Link sync found may have no
/// characters (its battle had left the game's short log): see <see cref="GuildWarRules.LineupFits"/>.</summary>
public sealed class GuildWarLineup
{
    public List<GuildWarLineupUnit> Characters { get; set; } = [];

    public GuildWarLineupUnit? Mow { get; set; }

    public IEnumerable<string> UnitIds() =>
        Mow is null ? Characters.Select(unit => unit.UnitId) : [.. Characters.Select(unit => unit.UnitId), Mow.UnitId];

    /// <summary>Whether <paramref name="other"/> holds the same units with the same progression and levels.</summary>
    public bool SameAs(GuildWarLineup other) =>
        Characters.Count == other.Characters.Count
        && Characters.Zip(other.Characters).All(pair => pair.First.SameAs(pair.Second))
        && (Mow is null ? other.Mow is null : other.Mow is not null && Mow.SameAs(other.Mow));
}

/// <summary>A lineup unit as the player had it: progression, rank (null for a MoW), XP level and ability levels.</summary>
public sealed class GuildWarLineupUnit
{
    public string UnitId { get; set; } = string.Empty;

    public GameDomain.UnitProgression Progression { get; set; }

    public GameDomain.UnitRank? Rank { get; set; }

    public int XpLevel { get; set; }

    public List<int> AbilityLevels { get; set; } = [];

    public bool SameAs(GuildWarLineupUnit other) =>
        UnitId == other.UnitId
        && Progression == other.Progression
        && Rank == other.Rank
        && XpLevel == other.XpLevel
        && AbilityLevels.SequenceEqual(other.AbilityLevels);
}

/// <summary>What the player saw on the other side: optional, every field optional.</summary>
public sealed class GuildWarEnemy
{
    public List<GuildWarEnemyUnit> Characters { get; set; } = [];

    public GuildWarEnemyUnit? Mow { get; set; }

    /// <summary>The war's season buffs that were active, each once, with how many zones gave it (the level shown on
    /// the in-game icon).</summary>
    public List<GuildWarEnemyBuff> Buffs { get; set; } = [];

    /// <summary>A board id of the season's map pool.</summary>
    public string? BoardId { get; set; }

    /// <summary>Whether <paramref name="other"/> notes the same units, buffs and board.</summary>
    public bool SameAs(GuildWarEnemy other) =>
        BoardId == other.BoardId
        && Characters.Count == other.Characters.Count
        && Characters.Zip(other.Characters).All(pair => pair.First.SameAs(pair.Second))
        && (Mow is null ? other.Mow is null : other.Mow is not null && Mow.SameAs(other.Mow))
        && Buffs.Count == other.Buffs.Count
        && Buffs.Zip(other.Buffs).All(pair => pair.First.Id == pair.Second.Id && pair.First.Count == pair.Second.Count);
}

public sealed class GuildWarEnemyUnit
{
    public string UnitId { get; set; } = string.Empty;

    public GuildWarRarity? Rarity { get; set; }

    public GameDomain.UnitRank? Rank { get; set; }

    public GuildWarEnemyUnitState? State { get; set; }

    /// <summary>Health the unit was left on, from the result screen; null when not noted. Sent with
    /// <see cref="HealthMax"/>.</summary>
    public int? HealthLeft { get; set; }

    /// <summary>The unit's maximum Health on the result screen; null when not noted.</summary>
    public int? HealthMax { get; set; }

    public bool SameAs(GuildWarEnemyUnit other) =>
        UnitId == other.UnitId
        && Rarity == other.Rarity
        && Rank == other.Rank
        && State == other.State
        && HealthLeft == other.HealthLeft
        && HealthMax == other.HealthMax;
}

/// <summary>An active buff and how many of the enemy's zones gave it (each adds a level, and the levels stack).</summary>
public sealed class GuildWarEnemyBuff
{
    public string Id { get; set; } = string.Empty;

    public int Count { get; set; } = 1;
}
