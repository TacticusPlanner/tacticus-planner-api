using FastEndpoints;
using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Api.Features.Auth;
using TacticusPlanner.Api.Http;
using TacticusPlanner.Domain.GuildRaids;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.Domain.UserSettings;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Guilds;

public sealed class GetGuildRaidReadinessEndpoint : EndpointWithoutRequest<GuildRaidReadinessResponse>
{
    /// <summary>The newest stored seasons whose hits show which comps a player uses, when they are active and what a
    /// bomb does.</summary>
    private const int RecentSeasons = 2;

    public override void Configure()
    {
        Get("guild/raid/readiness");
        Summary(summary =>
        {
            summary.Summary = "Estimates each current member's raid tokens and bomb right now, with the guild's totals and "
                + "the raid comps each player used, as far as the caller's raid access allows.";
            summary.Description = "An estimate is the player's last sync of the last 14 days, plus regeneration, minus the "
                + "raid hits stored since. Without one it comes from the guild's stored hits alone, and `atMost` is above "
                + "`current` while they leave a range. NotShared: the player keeps their readiness from the guild. "
                + "NoData: neither a sync nor the guild's hits were ever read. Burned tokens are those a player at the "
                + "maximum missed in the newest stored season. Totals cover every member, whatever the caller's "
                + "level. A role that doesn't see the Overview, the page with the roster, gets its own row only. Reads only stored data and never calls the Tacticus API.";
            summary.Response<GuildRaidReadinessResponse>(StatusCodes.Status200OK, "The guild's readiness.");
            summary.Response(StatusCodes.Status401Unauthorized, "The request is missing required identity claims.");
            summary.Response(StatusCodes.Status403Forbidden,
                "guildRaidAccessDenied: None.");
            summary.Response(StatusCodes.Status404NotFound, "The authenticated account/profile has not been provisioned.");
            summary.Response(StatusCodes.Status409Conflict, "guildNotLinked: no registered guild is linked to the caller.");
        });
    }

    public override async Task HandleAsync(CancellationToken ct)
    {
        var db = Resolve<PlannerDbContext>();
        if (await GuildRaidReadAccess.ResolveCallerAsync(this, db, ProcessorState<CurrentUserState>().ProfileId, ct)
            is not { } linked)
        {
            return;
        }

        var (guild, caller) = linked;
        var settings = guild.RaidSettings ?? GuildRaidSettings.Default;
        var access = GuildRaidAccessPolicy.Effective(caller, settings);
        if (access == GuildRaidAccess.None)
        {
            await this.SendProblemAsync(
                StatusCodes.Status403Forbidden, ct, "The guild's raid access level does not allow this read.",
                GuildRaidReadAccess.AccessDeniedIssueCode);
            return;
        }

        // Your overview, which every role sees, needs the totals and the own row. Only the Overview shows the roster.
        if (access == GuildRaidAccess.WholeGuild
            && GuildRaidPageAccess.IsHidden(settings, caller.Role, GuildRaidPage.Overview))
        {
            access = GuildRaidAccess.OwnAndAggregates;
        }

        var asOf = Resolve<TimeProvider>().GetUtcNow();
        var hitsObservedAt = await db.GuildRaidSyncStates.AsNoTracking()
            .Where(state => state.GuildId == guild.Id)
            .Select(state => state.ObservedAt)
            .SingleOrDefaultAsync(ct);

        var members = guild.Members.Where(member => member.TacticusUserIdHash is not null).ToList();
        var players = await GuildRaidReadAccess.PlayersAsync(
            db, Resolve<GuildPlayerRegistry>(), guild, caller,
            [.. members.Select(member => (member.TacticusUserIdHash!.Value,
                (string?)GuildRaidEntryNormalizer.UserIdSuffixOf(member.TacticusUserId.Value)))],
            ct);

        var verified = members.Where(member => member.IsVerified()).Select(member => member.ProfileId!.Value).ToList();
        var optedOut = await OptedOutAsync(db, verified, ct);
        // Whoever opted out keeps their data unread, except from themselves.
        var syncs = await SyncsAsync(
            db, [.. verified.Where(profile => !optedOut.Contains(profile) || profile == caller.ProfileId)], ct);
        var seasons = await db.GuildRaidSeasons.AsNoTracking()
            .Where(season => season.GuildId == guild.Id)
            .OrderByDescending(season => season.SeasonNumber)
            .Take(RecentSeasons)
            .Select(season => new { season.Id, season.SeasonNumber })
            .ToListAsync(ct);
        var seasonIds = seasons.ConvertAll(season => season.Id);
        var comps = await CompIdsAsync(db, seasonIds, ct);
        var recentHits = await RecentHitsAsync(db, seasonIds, ct);
        var spends = recentHits.ToLookup(
            hit => hit.PlayerKey, hit => new GuildRaidReadinessSpend(hit.At, hit.DamageType), StringComparer.Ordinal);
        var firstHits = GuildRaidReadinessCalculator.WithoutGap(recentHits, seasons.FirstOrDefault()?.SeasonNumber)
            .GroupBy(hit => hit.PlayerKey, StringComparer.Ordinal)
            .ToDictionary(player => player.Key, player => player.Min(hit => hit.At), StringComparer.Ordinal);
        DateTimeOffset? hitsBegin = firstHits.Count > 0 ? firstHits.Values.Min() : null;
        var bombers = recentHits.Where(hit => hit.DamageType == GuildRaidDamageType.Bomb)
            .Select(hit => hit.PlayerKey)
            .ToHashSet(StringComparer.Ordinal);
        var active = GuildRaidReadinessCalculator.UsuallyActiveAt(recentHits, asOf);

        var full = GuildRaidReadinessCalculator.Compute(
            members.Select(member =>
            {
                var key = GuildClaimEvaluator.Key(member.TacticusUserIdHash!.Value);
                var profile = member.IsVerified() ? member.ProfileId : null;
                return new GuildRaidReadinessMember(
                    players[key],
                    profile is not null,
                    profile is { } id && optedOut.Contains(id),
                    profile is { } synced ? syncs.GetValueOrDefault(synced) : null,
                    [.. spends[key]],
                    comps.GetValueOrDefault(key) ?? [],
                    hitsBegin is { } begin
                        ? GuildRaidReadinessCalculator.KnownSince(
                            member.CreatedAt, begin, firstHits.TryGetValue(key, out var first) ? first : null)
                        : null,
                    bombers.Contains(key),
                    active.Contains(key));
            }),
            asOf,
            hitsObservedAt,
            GuildRaidReadinessCalculator.BombDamageOf(recentHits),
            GuildRaidReadinessCalculator.SoFar(
                GuildRaidSeasonCalendar.From(Resolve<IGameCatalogProvider>()), seasons.FirstOrDefault()?.SeasonNumber, asOf));
        await Send.OkAsync(GuildRaidReadinessCalculator.Shape(full, access), ct);
    }

    private static async Task<IReadOnlySet<ProfileId>> OptedOutAsync(
        PlannerDbContext db, IReadOnlyCollection<ProfileId> profiles, CancellationToken ct)
    {
        // IgnoreQueryFilters: the members are other profiles than the caller.
        var stored = await db.UserSettings.IgnoreQueryFilters().AsNoTracking()
            .Where(settings => profiles.Contains(settings.Id))
            .Select(settings => new { settings.Id, settings.Settings })
            .ToListAsync(ct);
        return stored
            .Where(entry => entry.Settings.EffectivePreferences.HasFlag(UserPreferences.GuildRaidHideReadiness))
            .Select(entry => entry.Id)
            .ToHashSet();
    }

    private static async Task<IReadOnlyDictionary<ProfileId, GuildRaidReadinessSync>> SyncsAsync(
        PlannerDbContext db, IReadOnlyCollection<ProfileId> profiles, CancellationToken ct) =>
        await GuildMemberPlayerData.SyncedWithCurrentKey(db)
            .Where(snapshot => profiles.Contains(snapshot.Id))
            .Select(snapshot => new { snapshot.Id, snapshot.SyncedAt, snapshot.LiveProgress.GameModeTokens.GuildRaid })
            .ToDictionaryAsync(entry => entry.Id, entry => new GuildRaidReadinessSync(entry.SyncedAt, entry.GuildRaid), ct);

    private static async Task<IReadOnlyList<GuildRaidRecentHit>> RecentHitsAsync(
        PlannerDbContext db, List<GuildRaidSeasonId> seasonIds, CancellationToken ct)
    {
        var hits = await db.GuildRaidAttacks.AsNoTracking()
            .Where(attack => seasonIds.Contains(attack.GuildRaidSeasonId))
            .Select(attack => new
            {
                attack.Season!.SeasonNumber,
                attack.TacticusUserIdHash,
                At = attack.StartedAt ?? attack.CompletedAt,
                attack.DamageType,
                attack.DamageDealt,
                attack.RemainingHp,
            })
            .ToListAsync(ct);
        return hits.ConvertAll(hit => new GuildRaidRecentHit(
            hit.SeasonNumber, GuildClaimEvaluator.Key(hit.TacticusUserIdHash), hit.At, hit.DamageType,
            hit.DamageDealt, hit.RemainingHp));
    }

    private async Task<IReadOnlyDictionary<string, IReadOnlyList<string>>> CompIdsAsync(
        PlannerDbContext db, List<GuildRaidSeasonId> seasonIds, CancellationToken ct)
    {
        var lineups = await db.GuildRaidAttacks.AsNoTracking()
            .Where(attack => seasonIds.Contains(attack.GuildRaidSeasonId) && attack.DamageType == GuildRaidDamageType.Battle)
            .Select(attack => new { attack.TacticusUserIdHash, attack.Units })
            .ToListAsync(ct);
        var served = Resolve<IGameCatalogProvider>().Current.GuildRaidMetaView.Comps;
        return lineups
            .GroupBy(hit => GuildClaimEvaluator.Key(hit.TacticusUserIdHash), StringComparer.Ordinal)
            .ToDictionary(
                hits => hits.Key,
                hits => GuildRaidCompMatcher.CompIds(
                    hits.Select(hit => hit.Units
                        .Where(unit => unit.Kind == GuildRaidAttackUnitKind.Hero)
                        .Select(unit => unit.UnitId)
                        .ToHashSet(StringComparer.Ordinal)),
                    served),
                StringComparer.Ordinal);
    }
}
