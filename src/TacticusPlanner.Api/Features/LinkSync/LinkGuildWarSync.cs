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
        if (war is { EndedAt: not null } && current is { GameWarId: null, Attacks.Count: 0 }
            && section.EndsOn > now && section.TokensLeft > 0)
        {
            // The player started a new war while the game's war still runs and logged nothing in it: the game's war is
            // current again, so Auto mode fills the war they see. Two saves, for the one-current-war index.
            db.GuildWars.Remove(current);
            await db.SaveChangesAsync(ct);
            war.EndedAt = null;
        }
        else if (war is null)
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
        war.Sync = new GuildWarSync
        {
            EndsAt = GuildWarsService.Stored(section.EndsOn),
            TokensUsed = Math.Clamp(season.MaxAttempts - section.TokensLeft, 0, season.MaxAttempts),
            UnitIds = [.. section.UsedUnitIds.Distinct(StringComparer.Ordinal)],
            SyncedAt = now,
        };

        List<(LinkGuildWarAttack Item, Mapped Mapped)> items =
        [
            .. section.Attacks
                .Select(item => (Item: item, Mapped: Map(item, war, facts, season)))
                .Where(entry => entry.Mapped is not null)
                .Select(entry => (entry.Item, entry.Mapped!)),
        ];

        var matches = GuildWarRules.MatchFound(war, [.. items.Select(entry => new GuildWarFoundAttack(
            entry.Item.Key, entry.Item.ZoneId, entry.Item.Slot, entry.Item.Row, entry.Item.Column, entry.Mapped.Result,
            [.. entry.Mapped.Lineup.UnitIds()]))]);
        // Each written attack's enemy as the file has it over what was noted, assigned once its earlier kills are
        // marked, so an attack the file shows as before keeps its revision.
        var enemies = new List<(GuildWarAttack Attack, GuildWarEnemy Enemy)>();
        for (var index = 0; index < items.Count; index++)
        {
            var (item, mapped) = items[index];
            if (matches[index] is { } existing)
            {
                Update(existing, item, mapped, now);
                enemies.Add((existing, MergeEnemy(existing.Enemy, mapped.Enemy)));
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
            enemies.Add((attack, mapped.Enemy));
        }

        foreach (var (attack, enemy) in enemies.OrderBy(entry => entry.Attack.AttackedAt).ThenBy(entry => entry.Attack.Id.Value))
        {
            var marked = MarkKilledEarlier(enemy, GuildWarRules.KilledEarlier(war, attack));
            if (attack.Enemy is null || !attack.Enemy.SameAs(marked))
                attack.Enemy = marked;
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
        foreach (var (attack, enemy) in war.Attacks
                     .Where(attack => attack.Enemy is not null)
                     .Select(attack => (attack, attack.Enemy!)))
        {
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

    /// <summary>Sets what the file knows of the target and result (the enemy is set last, see above). Assigning an equal
    /// value changes nothing, so an attack the file shows as before keeps its revision.</summary>
    private static void Apply(GuildWarAttack attack, LinkGuildWarAttack item, Mapped mapped)
    {
        attack.SourceKey = item.Key;
        attack.ZoneId = item.ZoneId;
        attack.Slot = item.Slot;
        attack.RarityCap = mapped.RarityCap;
        attack.Result = mapped.Result;
        attack.Row = item.Row;
        attack.Column = item.Column;
    }

    /// <summary>A defender an earlier attack on the same slot killed is not this attack's kill: the file marks every
    /// dead defender of a beaten slot, whoever killed it.</summary>
    private static GuildWarEnemy MarkKilledEarlier(GuildWarEnemy enemy, IReadOnlySet<string> earlier)
    {
        if (earlier.Count == 0)
            return enemy;
        GuildWarEnemyUnit Mark(GuildWarEnemyUnit unit) =>
            (unit.State is null or GuildWarEnemyUnitState.Killed) && earlier.Contains(unit.UnitId)
                ? new GuildWarEnemyUnit
                {
                    UnitId = unit.UnitId,
                    Rarity = unit.Rarity,
                    Rank = unit.Rank,
                    State = GuildWarEnemyUnitState.KilledEarlier,
                    HealthLeft = unit.HealthMax is null ? null : 0,
                    HealthMax = unit.HealthMax,
                }
                : unit;
        return new GuildWarEnemy
        {
            Characters = [.. enemy.Characters.Select(Mark)],
            Mow = enemy.Mow is { } mow ? Mark(mow) : null,
            Buffs = enemy.Buffs,
            BoardId = enemy.BoardId,
        };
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

        // Killed: it ended on 0 of the file's maximum, or of the noted one. The file can't tell who killed it, so a
        // unit noted as killed in an earlier attack stays so.
        var max = file.HealthMax ?? noted.HealthMax;
        return new GuildWarEnemyUnit
        {
            UnitId = file.UnitId,
            Rarity = file.Rarity ?? noted.Rarity,
            Rank = file.Rank ?? noted.Rank,
            State = noted.State == GuildWarEnemyUnitState.KilledEarlier ? noted.State : file.State,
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
