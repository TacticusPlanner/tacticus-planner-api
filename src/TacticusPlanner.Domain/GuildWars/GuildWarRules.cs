namespace TacticusPlanner.Domain.GuildWars;

/// <summary>Limits of wars and attacks (<c>guild-war-offense</c>).</summary>
public static class GuildWarValidation
{
    public const int MaxIdLength = 64;

    public const int Slots = 5;

    public const int MaxLineupCharacters = 5;

    public const int MaxEnemyCharacters = 5;

    public const int MaxBuffIds = 30;

    /// <summary>The most zones one buff can come from (the game ships its values for 15 levels).</summary>
    public const int MaxBuffCount = 15;

    /// <summary>The battlefield's rows (row 0 is the Frontline trenches) and columns.</summary>
    public const int GridRows = 5;

    public const int GridColumns = 3;

    /// <summary>The highest Health an enemy unit's noted Health may be.</summary>
    public const int MaxHealth = 10_000_000;

    public const int MaxNotesLength = 200;

    public const int MaxXpLevel = 100;

    public const int MaxAbilityLevel = 100;

    public const int MaxAbilityLevels = 2;

    /// <summary>How far past now a sent <c>attackedAt</c> may be, for clock skew between devices.</summary>
    public static readonly TimeSpan MaxAttackedAtSkew = TimeSpan.FromMinutes(5);

    /// <summary>The earliest <c>attackedAt</c> accepted: before the game had Guild Wars.</summary>
    public static readonly DateTimeOffset MinAttackedAt = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
}

/// <summary>A season's facts the rules read: its zones and their tier per battlefield level, its tiers' slot caps, buffs
/// and boards, attacks per war, each zone's kind (twin zones share one) and the zones that can't be moved (the
/// Frontline trenches, always in row 0).</summary>
public sealed record GuildWarSeasonFacts(
    int MaxAttempts,
    IReadOnlyDictionary<int, IReadOnlyDictionary<string, string>> ZoneTiersByLevel,
    IReadOnlyDictionary<string, IReadOnlyList<GuildWarRarity>> TierCaps,
    IReadOnlySet<string> ZoneIds,
    IReadOnlySet<string> BuffIds,
    IReadOnlySet<string> BoardIds,
    IReadOnlyDictionary<string, string> ZoneKinds,
    IReadOnlySet<string> FixedZoneIds
);

/// <summary>The catalog facts the war rules read, as plain values so the domain keeps no catalog reference.</summary>
public sealed record GuildWarRuleFacts(
    IReadOnlySet<string> CharacterIds,
    IReadOnlySet<string> MowIds,
    IReadOnlyDictionary<string, GuildWarSeasonFacts> Seasons
);

/// <summary>The target and units of an attack being created or updated, the attack it continues and where on the
/// battlefield it struck (row and column together, or neither).</summary>
public sealed record GuildWarAttackDraft(
    string ZoneId,
    int Slot,
    GuildWarLineup Lineup,
    GuildWarEnemy? Enemy,
    GuildWarAttackId? PreviousAttackId = null,
    int? Row = null,
    int? Column = null
);

/// <summary>An attack as a Link sync found it in the game file: its key (stable across syncs), target, result and
/// lineup units (none when the battle had left the file's short log).</summary>
public sealed record GuildWarFoundAttack(
    string Key,
    string ZoneId,
    int Slot,
    int? Row,
    int? Column,
    GuildWarAttackResult Result,
    IReadOnlyCollection<string> UnitIds
);

/// <summary>
/// The one evaluator for attack writes (design D6, D7): the first rule an attack breaks, in the order of
/// <see cref="GuildWarAttackRuleCode"/>, or null when it may be saved, plus the rarity cap of its target.
/// </summary>
public static class GuildWarRules
{
    /// <summary>Why <paramref name="seasonId"/> and <paramref name="battlefieldLevel"/> cannot be a war's settings
    /// (<c>guildWarUnknownSeason</c>, <c>guildWarUnknownLevel</c>), or null when they can.</summary>
    public static string? SettingsProblem(GuildWarRuleFacts facts, string seasonId, int battlefieldLevel) =>
        !facts.Seasons.TryGetValue(seasonId, out var season) ? UnknownSeason
        : !season.ZoneTiersByLevel.ContainsKey(battlefieldLevel) ? UnknownLevel
        : null;

    public const string UnknownSeason = "guildWarUnknownSeason";

    public const string UnknownLevel = "guildWarUnknownLevel";

    /// <summary>The rarity cap of <paramref name="zoneId"/> slot <paramref name="slot"/> in <paramref name="war"/>'s
    /// season at its battlefield level, or null when the season, level, zone or slot is not known.</summary>
    public static GuildWarRarity? RarityCap(GuildWarRuleFacts facts, GuildWar war, string zoneId, int slot)
    {
        if (slot is < 0 or >= GuildWarValidation.Slots
            || !facts.Seasons.TryGetValue(war.SeasonId, out var season)
            || !season.ZoneTiersByLevel.TryGetValue(war.BattlefieldLevel, out var tiers)
            || !tiers.TryGetValue(zoneId, out var tierId)
            || !season.TierCaps.TryGetValue(tierId, out var caps))
            return null;
        return caps[slot];
    }

    /// <summary>
    /// The first rule <paramref name="draft"/> breaks in <paramref name="war"/>, or null. <paramref name="replacing"/>
    /// is the attack being updated (its own units and token do not count against it), null on create.
    /// </summary>
    /// <remarks>
    /// An update that keeps the zone and slot keeps the stored cap, so it skips the zone check: an attack stays
    /// editable after its war's season leaves the catalog (design D5). In such a season the enemy buffs and board can
    /// only keep the stored ones, since there is nothing to check new ones against. A create needs the cap, so a war
    /// whose season is not served takes no new attacks (<c>guildWarUnknownZone</c>).
    /// </remarks>
    public static GuildWarAttackRuleCode? Evaluate(
        GuildWarAttackDraft draft, GuildWar war, GuildWarAttack? replacing, GuildWarRuleFacts facts)
    {
        var season = facts.Seasons.GetValueOrDefault(war.SeasonId);
        var keepsTarget = replacing is not null && replacing.ZoneId == draft.ZoneId && replacing.Slot == draft.Slot;
        if (!keepsTarget && RarityCap(facts, war, draft.ZoneId, draft.Slot) is null)
            return GuildWarAttackRuleCode.UnknownZone;
        if (!UnitsKnown(draft, facts, season, replacing?.Enemy))
            return GuildWarAttackRuleCode.UnknownUnit;

        var others = war.Attacks.Where(attack => replacing is null || attack.Id != replacing.Id).ToList();
        if (draft.PreviousAttackId is { } previousId && !PreviousAttackFits(previousId, war, replacing))
            return GuildWarAttackRuleCode.UnknownPreviousAttack;
        if (!PositionFits(draft, season, others, replacing))
            return GuildWarAttackRuleCode.PositionConflict;
        var deployed = others.SelectMany(attack => attack.Lineup.UnitIds()).ToHashSet(StringComparer.Ordinal);
        if (draft.Lineup.UnitIds().Any(deployed.Contains))
            return GuildWarAttackRuleCode.UnitDeployed;
        // A create passed the zone check, so its season is served.
        if (replacing is null && others.Count >= season!.MaxAttempts)
            return GuildWarAttackRuleCode.TokensSpent;
        return null;
    }

    /// <summary>Whether <paramref name="lineup"/> has enough characters: 1 to 5, or none on an attack a Link sync found
    /// (<paramref name="replacing"/> has a source key), whose battle had left the game's log before the player could
    /// see its lineup. A create always needs one.</summary>
    public static bool LineupFits(GuildWarLineup lineup, GuildWarAttack? replacing) =>
        lineup.Characters.Count <= GuildWarValidation.MaxLineupCharacters
        && (lineup.Characters.Count >= 1 || replacing?.SourceKey is not null);

    /// <summary>
    /// The attack of <paramref name="war"/> each found attack is, or null for a new one (<c>link-sync</c>, "Attacks
    /// the file shows are matched once"). First the attack with the same key. Then any attack sharing a lineup unit,
    /// whatever its zone, cell or result: a unit attacks once per war, so that is the same attack (matching it keeps
    /// the war free of a unit deployed twice). Last, only when one of the two lineups is empty, an attack logged by
    /// hand on the same zone (and cell, when noted) and slot with the same result or none yet. Each attack is
    /// matched at most once, and each pass runs for every found attack before the next.
    /// </summary>
    public static GuildWarAttack?[] MatchFound(GuildWar war, IReadOnlyList<GuildWarFoundAttack> found)
    {
        var matches = new GuildWarAttack?[found.Count];
        var claimed = new HashSet<GuildWarAttackId>();
        var attacks = war.OrderedAttacks().ToList();
        for (var index = 0; index < found.Count; index++)
        {
            var key = found[index].Key;
            matches[index] = Claim(attacks, claimed, attack => attack.SourceKey == key);
        }

        for (var index = 0; index < found.Count; index++)
        {
            var units = found[index].UnitIds;
            if (matches[index] is null && units.Count > 0)
                matches[index] = Claim(attacks, claimed, attack => attack.Lineup.UnitIds().Any(units.Contains));
        }

        for (var index = 0; index < found.Count; index++)
        {
            var item = found[index];
            if (matches[index] is not null)
                continue;
            matches[index] = Claim(attacks, claimed, attack => attack.SourceKey is null
                && attack.ZoneId == item.ZoneId
                && attack.Slot == item.Slot
                && (attack.Row is null || item.Row is null || (attack.Row == item.Row && attack.Column == item.Column))
                && (attack.Result is null || attack.Result == item.Result)
                && (item.UnitIds.Count == 0 || !attack.Lineup.UnitIds().Any()));
        }

        return matches;
    }

    private static GuildWarAttack? Claim(
        List<GuildWarAttack> attacks, HashSet<GuildWarAttackId> claimed, Func<GuildWarAttack, bool> predicate)
    {
        var attack = attacks.FirstOrDefault(attack => !claimed.Contains(attack.Id) && predicate(attack));
        if (attack is not null)
            claimed.Add(attack.Id);
        return attack;
    }

    /// <summary>The defenders of <paramref name="attack"/> that an earlier attack of <paramref name="war"/> on the same
    /// zone (and cell, when both noted) and slot already killed: not this attack's kills.</summary>
    public static IReadOnlySet<string> KilledEarlier(GuildWar war, GuildWarAttack attack)
    {
        var killed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var earlier in war.OrderedAttacks().TakeWhile(other => other.Id != attack.Id))
        {
            if (earlier.ZoneId != attack.ZoneId || earlier.Slot != attack.Slot || earlier.Enemy is not { } enemy
                || (earlier.Row is not null && attack.Row is not null
                    && (earlier.Row != attack.Row || earlier.Column != attack.Column)))
                continue;
            killed.UnionWith(enemy.Characters.Append(enemy.Mow)
                .Where(unit => unit?.State is GuildWarEnemyUnitState.Killed or GuildWarEnemyUnitState.KilledEarlier)
                .Select(unit => unit!.UnitId));
        }

        return killed;
    }

    /// <summary>Whether <paramref name="previousId"/> is another attack of <paramref name="war"/> whose own chain of
    /// earlier attacks does not lead back to the attack being updated.</summary>
    private static bool PreviousAttackFits(GuildWarAttackId previousId, GuildWar war, GuildWarAttack? replacing)
    {
        var byId = war.Attacks.ToDictionary(attack => attack.Id);
        var seen = new HashSet<GuildWarAttackId>();
        for (GuildWarAttackId? id = previousId; id is { } current;)
        {
            if (!byId.TryGetValue(current, out var attack) || current == replacing?.Id || !seen.Add(current))
                return false;
            id = attack.PreviousAttackId;
        }

        return true;
    }

    /// <summary>
    /// Whether the draft's battlefield cell fits: the Frontline trenches only in row 0 and every other zone in rows 1
    /// to 4, no other zone kind already attacked in that cell this war, and no more cells for a kind than the
    /// battlefield has copies of it. A war whose season left the catalog can only keep the stored cell.
    /// </summary>
    private static bool PositionFits(
        GuildWarAttackDraft draft, GuildWarSeasonFacts? season, IReadOnlyList<GuildWarAttack> others,
        GuildWarAttack? replacing)
    {
        if (draft.Row is not { } row || draft.Column is not { } column)
            return true;
        if (season is null)
            return replacing?.Row == row && replacing.Column == column;
        if (!season.ZoneKinds.TryGetValue(draft.ZoneId, out var kind))
            return false;
        if (season.FixedZoneIds.Contains(draft.ZoneId) != (row == 0))
            return false;

        var placed = others.Where(attack => attack.Row is not null && attack.Column is not null).ToList();
        if (placed.Any(attack => attack.Row == row && attack.Column == column
                && season.ZoneKinds.GetValueOrDefault(attack.ZoneId, attack.ZoneId) != kind))
            return false;
        var cells = placed
            .Where(attack => season.ZoneKinds.GetValueOrDefault(attack.ZoneId, attack.ZoneId) == kind)
            .Select(attack => (attack.Row!.Value, attack.Column!.Value))
            .Append((row, column))
            .Distinct()
            .Count();
        return cells <= season.ZoneKinds.Values.Count(value => value == kind);
    }

    private static bool UnitsKnown(
        GuildWarAttackDraft draft, GuildWarRuleFacts facts, GuildWarSeasonFacts? season, GuildWarEnemy? stored)
    {
        if (!LineupKnown(draft.Lineup.Characters.Select(unit => unit.UnitId), draft.Lineup.Mow?.UnitId, facts))
            return false;
        if (draft.Enemy is not { } enemy)
            return true;
        Func<string, bool> buffKnown = season is not null
            ? season.BuffIds.Contains
            : id => stored?.Buffs.Any(buff => buff.Id == id) == true;
        var buffIds = enemy.Buffs.Select(buff => buff.Id).ToList();
        var boardKnown = enemy.BoardId is null
            || (season is not null ? season.BoardIds.Contains(enemy.BoardId) : enemy.BoardId == stored?.BoardId);
        return LineupKnown(enemy.Characters.Select(unit => unit.UnitId), enemy.Mow?.UnitId, facts)
            && buffIds.All(buffKnown)
            && buffIds.Distinct(StringComparer.Ordinal).Count() == buffIds.Count
            && boardKnown;
    }

    private static bool LineupKnown(IEnumerable<string> characterIds, string? mowId, GuildWarRuleFacts facts)
    {
        var characters = characterIds.ToList();
        return characters.All(facts.CharacterIds.Contains)
            && characters.Distinct(StringComparer.Ordinal).Count() == characters.Count
            && (mowId is null || facts.MowIds.Contains(mowId));
    }
}
