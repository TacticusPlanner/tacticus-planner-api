using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.GuildWars;
using TacticusPlanner.Domain.GuildWars;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.GameDomain;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.LinkSync;

/// <summary>
/// Writes a Link sync's <c>guildWar</c> section into the profile's wars (<c>link-sync</c>, "A Guild War section syncs
/// the live war"): finds or starts the war, keeps the file's counts on it, and upserts the attacks the file shows.
/// Runs under the profile lock, like every other war write.
/// </summary>
internal static class LinkGuildWarSync
{
    public const string Won = "won";
    public const string Lost = "lost";

    /// <summary>How long before the game's war start a war logged by hand may have started and still be adopted: the
    /// prep phase, when players already open the planner.</summary>
    public static readonly TimeSpan AdoptWindow = TimeSpan.FromDays(2);

    /// <summary>What the section did: whether it wrote the war, and its written and skipped attack counts.</summary>
    public sealed record Outcome(bool Wrote, int Written, int Skipped)
    {
        public static Outcome Skip(int skipped) => new(false, 0, skipped);
    }

    public static async Task<Outcome> ApplyAsync(
        PlannerDbContext db,
        ProfileId profileId,
        LinkGuildWarSection section,
        GuildWarRuleFacts facts,
        DateTimeOffset now,
        DateTimeOffset fileWrittenAt,
        CancellationToken ct)
    {
        // A season or level this catalog does not serve can't hold a war: nothing is written, and the next sync
        // (with a newer catalog) tries again.
        if (GuildWarRules.SettingsProblem(facts, section.SeasonId, section.BattlefieldLevel) is not null)
            return Outcome.Skip(section.Attacks.Count);
        var season = facts.Seasons[section.SeasonId];

        // Scoped to the profile by the query filter.
        var wars = await db.GuildWars
            .Include(war => war.Attacks)
            .Where(war => war.EndedAt == null || war.GameWarId == section.GameWarId)
            .ToListAsync(ct);
        var current = wars.FirstOrDefault(war => war.EndedAt == null);
        var war = wars.FirstOrDefault(war => war.GameWarId == section.GameWarId);
        if (war is null)
        {
            if (current is not null && current.GameWarId is null && Adoptable(current, section, season))
            {
                war = current;
                FitToSeason(war, season);
            }
            else if (current is not null && current.StartedAt > section.EndsOn)
            {
                // A later war is current: an old file must not end it.
                return Outcome.Skip(section.Attacks.Count);
            }
            else
            {
                if (current is not null)
                {
                    // Two saves: the ended war leaves the one-current-war index before the new one enters it.
                    current.EndedAt = now;
                    await db.SaveChangesAsync(ct);
                }

                war = GuildWar.Start(
                    profileId, section.SeasonId, section.BattlefieldLevel, GuildWarsService.Stored(section.StartsOn));
                db.GuildWars.Add(war);
            }
        }

        // Only a real change is saved, and the synced counts stay out of the war's revision, so an editor the player
        // has open does not go stale on every sync.
        war.GameWarId = section.GameWarId;
        war.SeasonId = section.SeasonId;
        war.BattlefieldLevel = section.BattlefieldLevel;
        war.GameWarEndsAt = GuildWarsService.Stored(section.EndsOn);
        war.SyncedTokensUsed = Math.Clamp(season.MaxAttempts - section.TokensLeft, 0, season.MaxAttempts);
        war.SyncedUnitIds = [.. section.UsedUnitIds.Distinct(StringComparer.Ordinal)];
        war.SyncedAt = now;

        var items = new List<(LinkGuildWarAttack Item, Mapped Mapped)>();
        foreach (var item in section.Attacks)
        {
            if (Map(item, war, facts, season) is { } mapped)
                items.Add((item, mapped));
        }

        var matches = Match(war, items);
        for (var index = 0; index < items.Count; index++)
        {
            var (item, mapped) = items[index];
            if (matches[index] is { } existing)
            {
                Update(existing, item, mapped, now);
                continue;
            }

            var attack = new GuildWarAttack
            {
                Id = GuildWarAttackId.From(Guid.CreateVersion7()),
                WarId = war.Id,
                ProfileId = profileId,
                AttackedAt = AttackedAt(item.AttackedAt ?? fileWrittenAt, now),
                Lineup = mapped.Lineup,
                LostUnitIds = mapped.LostUnitIds,
                LineupFromSync = mapped.Lineup.UnitIds().Any(),
            };
            Apply(attack, item, mapped);
            war.Attacks.Add(attack);
            db.GuildWarAttacks.Add(attack);
        }

        return new Outcome(true, items.Count, section.Attacks.Count - items.Count);
    }

    /// <summary>A war logged by hand that started around the game's war and has no attack from before it. A war of
    /// another season is adopted only when every attack's zone is in the game's season.</summary>
    private static bool Adoptable(GuildWar war, LinkGuildWarSection section, GuildWarSeasonFacts season) =>
        war.StartedAt >= section.StartsOn - AdoptWindow
        && war.StartedAt <= section.EndsOn
        && war.Attacks.All(attack => attack.AttackedAt >= section.StartsOn - GuildWarValidation.MaxAttackedAtSkew)
        && (war.SeasonId == section.SeasonId || war.Attacks.All(attack => season.ZoneIds.Contains(attack.ZoneId)));

    /// <summary>Drops the buffs and board the game's season lacks from an adopted war's attacks, so they still pass
    /// the rules when the player edits them.</summary>
    private static void FitToSeason(GuildWar war, GuildWarSeasonFacts season)
    {
        foreach (var attack in war.Attacks)
        {
            if (attack.Enemy is not { } enemy)
                continue;
            var fitted = new GuildWarEnemy
            {
                Characters = [.. enemy.Characters.Select(Copy)],
                Mow = enemy.Mow is { } mow ? Copy(mow) : null,
                Buffs = [.. enemy.Buffs.Where(buff => season.BuffIds.Contains(buff.Id)).Select(Copy)],
                BoardId = enemy.BoardId is { } boardId && season.BoardIds.Contains(boardId) ? boardId : null,
            };
            if (!enemy.SameAs(fitted))
                attack.Enemy = fitted;
        }
    }

    /// <summary>
    /// The war's attack each file attack updates, or null to add one. First the attack it wrote before (same key).
    /// Then a hand-logged attack on the same zone (and cell, when noted) with the same result or none yet that shares
    /// a lineup unit, matched for every file attack before any slot match. Last the same slot (and result, or none),
    /// only when one of the two lineups is empty, since nothing else tells them apart.
    /// </summary>
    private static GuildWarAttack?[] Match(GuildWar war, List<(LinkGuildWarAttack Item, Mapped Mapped)> items)
    {
        var matches = new GuildWarAttack?[items.Count];
        var claimed = new HashSet<GuildWarAttackId>();
        for (var index = 0; index < items.Count; index++)
        {
            var key = items[index].Item.Key;
            if (war.Attacks.FirstOrDefault(attack => attack.SourceKey == key) is { } synced && claimed.Add(synced.Id))
                matches[index] = synced;
        }

        var handLogged = war.OrderedAttacks().Where(attack => attack.SourceKey is null).ToList();
        for (var index = 0; index < items.Count; index++)
        {
            var (item, mapped) = items[index];
            var units = mapped.Lineup.UnitIds().ToHashSet(StringComparer.Ordinal);
            if (matches[index] is not null || units.Count == 0)
                continue;
            matches[index] = Claim(handLogged, claimed, attack => SameTarget(attack, item)
                && (attack.Result is null || attack.Result == mapped.Result)
                && attack.Lineup.UnitIds().Any(units.Contains));
        }

        for (var index = 0; index < items.Count; index++)
        {
            var (item, mapped) = items[index];
            if (matches[index] is not null)
                continue;
            var fileLineupEmpty = !mapped.Lineup.UnitIds().Any();
            matches[index] = Claim(handLogged, claimed, attack => SameTarget(attack, item)
                && (attack.Result is null || attack.Result == mapped.Result)
                && attack.Slot == item.Slot
                && (fileLineupEmpty || !attack.Lineup.UnitIds().Any()));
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

    private static bool SameTarget(GuildWarAttack attack, LinkGuildWarAttack item) =>
        attack.ZoneId == item.ZoneId && (attack.Row is null || (attack.Row == item.Row && attack.Column == item.Column));

    /// <summary>
    /// Updates an attack the file shows. The lineup, lost units and time follow the file only while the lineup came
    /// from it (or there is none): one the player logged or saved has the roster's levels and stays as it is.
    /// </summary>
    private static void Update(GuildWarAttack attack, LinkGuildWarAttack item, Mapped mapped, DateTimeOffset now)
    {
        Apply(attack, item, mapped);
        if (!mapped.Lineup.UnitIds().Any() || !(attack.LineupFromSync || !attack.Lineup.UnitIds().Any()))
            return;

        if (!attack.Lineup.SameAs(mapped.Lineup))
            attack.Lineup = mapped.Lineup;
        attack.LostUnitIds = mapped.LostUnitIds;
        attack.LineupFromSync = true;
        if (item.AttackedAt is { } attackedAt)
            attack.AttackedAt = AttackedAt(attackedAt, now);
    }

    /// <summary>Sets what the file knows of the target and result. Assigning an equal value changes nothing, so an
    /// attack the file shows as before keeps its revision.</summary>
    private static void Apply(GuildWarAttack attack, LinkGuildWarAttack item, Mapped mapped)
    {
        attack.SourceKey = item.Key;
        attack.ZoneId = item.ZoneId;
        attack.Slot = item.Slot;
        attack.RarityCap = mapped.RarityCap;
        attack.Result = mapped.Result;
        attack.Row = item.Row;
        attack.Column = item.Column;
        var enemy = MergeEnemy(attack.Enemy, mapped.Enemy);
        if (attack.Enemy is null || !attack.Enemy.SameAs(enemy))
            attack.Enemy = enemy;
    }

    // The stored enemy's units and buffs are tracked as owned by it: a new enemy gets copies, never the same objects.
    private static GuildWarEnemyUnit Copy(GuildWarEnemyUnit unit) => new()
    {
        UnitId = unit.UnitId,
        Rarity = unit.Rarity,
        Rank = unit.Rank,
        State = unit.State,
        HealthLeft = unit.HealthLeft,
        HealthMax = unit.HealthMax,
    };

    private static GuildWarEnemyBuff Copy(GuildWarEnemyBuff buff) => new() { Id = buff.Id, Count = buff.Count };

    /// <summary>
    /// The file's enemy over what was noted: units, rarities, ranks, kills, buffs and board from the file; the noted
    /// state and Health of a unit the file shows alive (it has neither), and the noted units, buffs or board where the
    /// file has none.
    /// </summary>
    private static GuildWarEnemy MergeEnemy(GuildWarEnemy? noted, GuildWarEnemy file)
    {
        if (noted is null)
            return file;
        return new GuildWarEnemy
        {
            Characters = file.Characters.Count == 0
                ? [.. noted.Characters.Select(Copy)]
                : [.. file.Characters.Select(unit =>
                    MergeUnit(noted.Characters.FirstOrDefault(old => old.UnitId == unit.UnitId), unit))],
            Mow = file.Mow is null
                ? noted.Mow is { } mow ? Copy(mow) : null
                : MergeUnit(noted.Mow?.UnitId == file.Mow.UnitId ? noted.Mow : null, file.Mow),
            Buffs = file.Buffs.Count == 0 ? [.. noted.Buffs.Select(Copy)] : file.Buffs,
            BoardId = file.BoardId ?? noted.BoardId,
        };
    }

    private static GuildWarEnemyUnit MergeUnit(GuildWarEnemyUnit? noted, GuildWarEnemyUnit file)
    {
        if (noted is null)
            return file;
        if (file.State is null)
        {
            return new GuildWarEnemyUnit
            {
                UnitId = file.UnitId,
                Rarity = file.Rarity ?? noted.Rarity,
                Rank = file.Rank ?? noted.Rank,
                State = noted.State,
                HealthLeft = noted.HealthLeft,
                HealthMax = noted.HealthMax,
            };
        }

        // Killed: it ended on 0 of the file's maximum, or of the noted one.
        var max = file.HealthMax ?? noted.HealthMax;
        return new GuildWarEnemyUnit
        {
            UnitId = file.UnitId,
            Rarity = file.Rarity ?? noted.Rarity,
            Rank = file.Rank ?? noted.Rank,
            State = file.State,
            HealthLeft = max is null ? null : file.HealthLeft ?? 0,
            HealthMax = max,
        };
    }

    private static DateTimeOffset AttackedAt(DateTimeOffset value, DateTimeOffset now) =>
        GuildWarsService.Stored(value > now ? now : value < GuildWarValidation.MinAttackedAt ? now : value);

    private sealed record Mapped(
        GuildWarRarity RarityCap,
        GuildWarAttackResult Result,
        GuildWarLineup Lineup,
        List<string>? LostUnitIds,
        GuildWarEnemy Enemy);

    /// <summary>The attack in planner terms, or null when its zone or slot is not in the war's season and level.
    /// Units, buffs and a board the catalog does not know are left out.</summary>
    private static Mapped? Map(
        LinkGuildWarAttack item, GuildWar war, GuildWarRuleFacts facts, GuildWarSeasonFacts season)
    {
        if (GuildWarRules.RarityCap(facts, war, item.ZoneId, item.Slot) is not { } cap)
            return null;

        var lineup = new GuildWarLineup
        {
            Characters = [.. (item.Characters ?? [])
                .Where(unit => facts.CharacterIds.Contains(unit.UnitId))
                .Select(unit => LineupUnit(unit, rank: true))],
            Mow = item.Mow is { } mow && facts.MowIds.Contains(mow.UnitId) ? LineupUnit(mow, rank: false) : null,
        };
        var lineupUnits = lineup.UnitIds().ToHashSet(StringComparer.Ordinal);
        List<string>? lost = item.Characters is null
            ? null
            : [.. (item.LostUnitIds ?? []).Where(lineupUnits.Contains).Distinct(StringComparer.Ordinal)];

        var enemy = new GuildWarEnemy
        {
            Characters = [.. item.Enemy.Characters
                .Where(unit => facts.CharacterIds.Contains(unit.UnitId))
                .Select(unit => EnemyUnit(unit, rank: true))],
            Mow = item.Enemy.Mow is { } enemyMow && facts.MowIds.Contains(enemyMow.UnitId)
                ? EnemyUnit(enemyMow, rank: false)
                : null,
            Buffs = [.. item.Enemy.Buffs
                .Where(buff => season.BuffIds.Contains(buff.Id))
                .Select(buff => new GuildWarEnemyBuff
                {
                    Id = buff.Id,
                    Count = Math.Clamp(buff.Count, 1, GuildWarValidation.MaxBuffCount),
                })],
            BoardId = item.Enemy.BoardId is { } boardId && season.BoardIds.Contains(boardId) ? boardId : null,
        };

        var result = item.Result == Won ? GuildWarAttackResult.Won : GuildWarAttackResult.Lost;
        return new Mapped(cap, result, lineup, lost, enemy);
    }

    private static GuildWarLineupUnit LineupUnit(LinkGuildWarUnit unit, bool rank) => new()
    {
        UnitId = unit.UnitId,
        Progression = (UnitProgression)unit.ProgressionIndex,
        Rank = rank && unit.Rank is { } value ? (UnitRank)value : null,
        // The file's battle log has no levels.
        XpLevel = 0,
        AbilityLevels = [],
    };

    private static GuildWarEnemyUnit EnemyUnit(LinkGuildWarEnemyUnit unit, bool rank)
    {
        var killed = unit.Killed == true;
        return new GuildWarEnemyUnit
        {
            UnitId = unit.UnitId,
            Rarity = Enum.Parse<GuildWarRarity>(ProgressionRules.RarityFor((UnitProgression)unit.ProgressionIndex)),
            Rank = rank && unit.Rank is { } value ? (UnitRank)value : null,
            State = killed ? GuildWarEnemyUnitState.Killed : null,
            // Health is noted in pairs; a killed unit ended on 0.
            HealthLeft = killed && unit.HealthMax is not null ? 0 : null,
            HealthMax = killed ? unit.HealthMax : null,
        };
    }
}
