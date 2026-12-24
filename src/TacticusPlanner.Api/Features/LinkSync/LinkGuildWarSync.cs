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
            if (current is not null && current.GameWarId is null && Adoptable(current, section))
            {
                war = current;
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

        war.GameWarId = section.GameWarId;
        war.SeasonId = section.SeasonId;
        war.BattlefieldLevel = section.BattlefieldLevel;
        war.GameWarEndsAt = GuildWarsService.Stored(section.EndsOn);
        war.SyncedTokensUsed = Math.Clamp(season.MaxAttempts - section.TokensLeft, 0, season.MaxAttempts);
        war.SyncedUnitIds = [.. section.UsedUnitIds.Distinct(StringComparer.Ordinal)];
        war.SyncedAt = now;
        if (db.Entry(war).State != EntityState.Added)
            db.Entry(war).State = EntityState.Modified;

        var written = 0;
        var skipped = 0;
        var claimed = new HashSet<GuildWarAttackId>();
        foreach (var item in section.Attacks)
        {
            if (Map(item, war, facts, season) is not { } mapped)
            {
                skipped++;
                continue;
            }

            var existing = war.Attacks.FirstOrDefault(attack => attack.SourceKey == item.Key)
                ?? Adoptable(war, item, mapped, claimed);
            if (existing is null)
            {
                var attack = new GuildWarAttack
                {
                    Id = GuildWarAttackId.From(Guid.CreateVersion7()),
                    WarId = war.Id,
                    ProfileId = profileId,
                    AttackedAt = AttackedAt(item.AttackedAt ?? fileWrittenAt, now),
                    Lineup = mapped.Lineup,
                    LostUnitIds = mapped.LostUnitIds,
                };
                Apply(attack, item, mapped);
                war.Attacks.Add(attack);
                db.GuildWarAttacks.Add(attack);
                claimed.Add(attack.Id);
            }
            else
            {
                var fromSync = existing.SourceKey is not null;
                Apply(existing, item, mapped);
                // A lineup logged by hand has the roster's levels; the file only knows ranks, so it fills a lineup
                // only when there is none.
                if (mapped.Lineup.Characters.Count > 0 && (fromSync || existing.Lineup.Characters.Count == 0))
                {
                    existing.Lineup = mapped.Lineup;
                    existing.LostUnitIds = mapped.LostUnitIds;
                }

                if (fromSync && item.AttackedAt is { } attackedAt)
                    existing.AttackedAt = AttackedAt(attackedAt, now);
                db.Entry(existing).State = EntityState.Modified;
                claimed.Add(existing.Id);
            }

            written++;
        }

        return new Outcome(true, written, skipped);
    }

    /// <summary>A war logged by hand that started around the game's war and has no attack from before it.</summary>
    private static bool Adoptable(GuildWar war, LinkGuildWarSection section) =>
        war.StartedAt >= section.StartsOn - AdoptWindow
        && war.StartedAt <= section.EndsOn
        && war.Attacks.All(attack => attack.AttackedAt >= section.StartsOn - GuildWarValidation.MaxAttackedAtSkew);

    /// <summary>
    /// A hand-logged attack of the war that is this file attack: same zone and result, the same cell or none, and
    /// either a shared lineup unit or the same slot. One that shares units wins over one that only shares the slot.
    /// </summary>
    private static GuildWarAttack? Adoptable(
        GuildWar war, LinkGuildWarAttack item, Mapped mapped, HashSet<GuildWarAttackId> claimed)
    {
        var candidates = war.OrderedAttacks()
            .Where(attack => attack.SourceKey is null
                && !claimed.Contains(attack.Id)
                && attack.ZoneId == item.ZoneId
                && attack.Result == mapped.Result
                && (attack.Row is null || (attack.Row == item.Row && attack.Column == item.Column)))
            .ToList();
        var units = mapped.Lineup.UnitIds().ToHashSet(StringComparer.Ordinal);
        return candidates.FirstOrDefault(attack => attack.Lineup.UnitIds().Any(units.Contains))
            ?? candidates.FirstOrDefault(attack => attack.Slot == item.Slot);
    }

    private static void Apply(GuildWarAttack attack, LinkGuildWarAttack item, Mapped mapped)
    {
        attack.SourceKey = item.Key;
        attack.ZoneId = item.ZoneId;
        attack.Slot = item.Slot;
        attack.RarityCap = mapped.RarityCap;
        attack.Result = mapped.Result;
        attack.Row = item.Row;
        attack.Column = item.Column;
        attack.Enemy = mapped.Enemy;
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
