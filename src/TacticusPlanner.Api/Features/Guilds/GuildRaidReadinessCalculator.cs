using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.PlayerData.Chunks;

namespace TacticusPlanner.Api.Features.Guilds;

public enum GuildRaidReadinessState
{
    /// <summary>The row carries the member's estimated tokens and bomb, from a sync or from the guild's hits.</summary>
    Shared,

    /// <summary>The member keeps their readiness from the guild.</summary>
    NotShared,

    /// <summary>Neither a usable sync nor the guild's hits were ever read.</summary>
    NoData,
}

/// <param name="SyncedAt">When the player's data the figures start from was last synced; null when they come from the
/// guild's hits.</param>
/// <param name="Tokens">Null, like <paramref name="Bomb"/>, unless <paramref name="State"/> is
/// <see cref="GuildRaidReadinessState.Shared"/> or the row is the opted-out caller's own.</param>
/// <param name="Burned">What the player burned in the season of <see cref="GuildRaidReadinessTotals.Burned"/>, from the
/// guild's hits alone; null with <paramref name="Tokens"/>, or when the hits or the calendar don't cover it.</param>
/// <param name="CompIds">The served <c>guild-raid-meta</c> comps the player fielded in the guild's two newest stored
/// seasons, in the catalog's order, whatever the state.</param>
public sealed record GuildRaidReadinessRow(
    GuildRaidPlayerRef Player,
    GuildRaidReadinessState State,
    DateTimeOffset? SyncedAt,
    GuildRaidReadinessBucket? Tokens,
    GuildRaidReadinessBucket? Bomb,
    GuildRaidBurnedTokens? Burned,
    IReadOnlyList<string> CompIds);

/// <param name="Members">The current members: the sum of the three player counts after it.</param>
/// <param name="TokensHeld">Over players who share, each counted at the least they can hold.</param>
/// <param name="TokensHeldAtMost">The same, each counted at the most.</param>
/// <param name="TokenSlots">The sum of the three slot counts after it.</param>
/// <param name="TokenSlotsShared">The token maximums of players who share.</param>
/// <param name="TokenSlotsNotShared">The game's maximum for each player who doesn't share.</param>
/// <param name="TokenSlotsNoData">The game's maximum for each player without data.</param>
/// <param name="BombPlayers">Players whose bomb is known and who don't keep it from the guild.</param>
/// <param name="BombsReady">Those of them who hold one.</param>
/// <param name="CappedPlayers">Players who share and are certainly at their token maximum.</param>
/// <param name="BombsAssumed">Those of <paramref name="BombsReady"/> that belong to a player with neither a sync nor a
/// bomb hit in the guild's two newest stored seasons.</param>
/// <param name="BombDamage">What a bomb of this guild does; null with too few bomb hits to tell.</param>
/// <param name="Burned">What the players who share burned together; null when no row tells.</param>
/// <param name="ActiveNow">The bombs of the players who usually attack at this hour.</param>
public sealed record GuildRaidReadinessTotals(
    int Members,
    int SharedPlayers,
    int NotSharedPlayers,
    int NoDataPlayers,
    int TokensHeld,
    int TokensHeldAtMost,
    int TokenSlots,
    int TokenSlotsShared,
    int TokenSlotsNotShared,
    int TokenSlotsNoData,
    int BombPlayers,
    int BombsReady,
    int CappedPlayers,
    int BombsAssumed,
    GuildRaidBombDamage? BombDamage,
    GuildRaidSeasonBurned? Burned,
    GuildRaidActiveBombs ActiveNow);

/// <param name="Season">The guild's newest stored season.</param>
/// <param name="Least">See <see cref="GuildRaidBurnedTokens"/>.</param>
/// <param name="Most">See <see cref="GuildRaidBurnedTokens"/>.</param>
public sealed record GuildRaidSeasonBurned(int Season, double Least, double Most);

/// <summary>The part of a season that is over: from its start to its end, or to now while it runs.</summary>
public sealed record GuildRaidSeasonSoFar(int Season, DateTimeOffset From, DateTimeOffset Until);

/// <summary>The range the guild's recent bomb hits fell in. The game rolls evenly between the two.</summary>
/// <param name="Lowest">The weakest hit that didn't kill; a target's last HP cuts a killing one short.</param>
/// <param name="Highest">The strongest hit.</param>
public sealed record GuildRaidBombDamage(int Lowest, int Highest);

/// <param name="From">The start of the current UTC hour.</param>
/// <param name="To">Its end.</param>
/// <param name="Players">Players whose bomb is known, who don't keep it from the guild, and who made a hit in this hour of
/// the day on at least <see cref="GuildRaidReadinessCalculator.ActiveDays"/> days of the guild's two newest stored
/// seasons.</param>
/// <param name="BombsReady">Those of them who hold a bomb.</param>
public sealed record GuildRaidActiveBombs(DateTimeOffset From, DateTimeOffset To, int Players, int BombsReady);

/// <summary>A hit of the guild's two newest stored seasons.</summary>
public sealed record GuildRaidRecentHit(
    int Season, string PlayerKey, DateTimeOffset At, GuildRaidDamageType DamageType, int DamageDealt, int RemainingHp);

/// <param name="AsOf">The server time the estimates are worked out for.</param>
/// <param name="HitsObservedAt">When the guild's raid hits were last read successfully; null when they never were. A
/// later hit is not counted, so an estimate can be too high until the next refresh.</param>
/// <param name="Totals">Over every current member, the same for every caller; null at Own.</param>
/// <param name="Players">The rows the caller's level allows, by label.</param>
public sealed record GuildRaidReadinessResponse(
    DateTimeOffset AsOf,
    DateTimeOffset? HitsObservedAt,
    GuildRaidReadinessTotals? Totals,
    IReadOnlyList<GuildRaidReadinessRow> Players);

/// <summary>A profile's player data, synced with the key it holds now.</summary>
/// <param name="GuildRaid">Null when the data has no Guild Raid tokens.</param>
public sealed record GuildRaidReadinessSync(DateTimeOffset SyncedAt, GuildRaidTokensRecord? GuildRaid);

/// <summary>When a stored hit started, and what it spent.</summary>
public sealed record GuildRaidReadinessSpend(DateTimeOffset At, GuildRaidDamageType DamageType);

/// <param name="Verified">Whether the member's claim by a Planner profile is verified.</param>
/// <param name="OptedOut">Whether that profile keeps its readiness from the guild.</param>
/// <param name="Sync">That profile's data; null without any.</param>
/// <param name="HasBombHit">Whether the guild's two newest stored seasons have a bomb hit of the member.</param>
/// <param name="UsuallyActiveNow">See <see cref="GuildRaidReadinessCalculator.UsuallyActiveAt"/>.</param>
/// <param name="Spends">The member's hits in the guild's two newest stored seasons.</param>
/// <param name="KnownSince">From when on <paramref name="Spends"/> holds every hit the member made; null when the guild
/// has no hits to tell from.</param>
public sealed record GuildRaidReadinessMember(
    GuildRaidPlayerRef Player,
    bool Verified,
    bool OptedOut,
    GuildRaidReadinessSync? Sync,
    IReadOnlyCollection<GuildRaidReadinessSpend> Spends,
    IReadOnlyList<string> CompIds,
    DateTimeOffset? KnownSince = null,
    bool HasBombHit = false,
    bool UsuallyActiveNow = false);

/// <summary>
/// Builds the readiness rows and totals (spec: guild-raid-readiness). Pure: the endpoint loads the members and shapes
/// the result to the caller's level, so a figure never depends on the level.
/// </summary>
public static class GuildRaidReadinessCalculator
{
    /// <summary>A sync older than this says too little about now.</summary>
    public static readonly TimeSpan MaxSyncAge = TimeSpan.FromDays(14);

    /// <summary>The game's raid token maximum, for a player without a usable sync.</summary>
    public const int DefaultTokenSlots = 3;

    /// <summary>How long the game takes to give a player one raid token back.</summary>
    public static readonly TimeSpan TokenRegeneration = TimeSpan.FromHours(12);

    /// <summary>How long the game takes to give a player their one bomb back.</summary>
    public static readonly TimeSpan BombRegeneration = TimeSpan.FromHours(18);

    /// <summary>On how many days a player must have made a hit in an hour of the day to count as usually active in it.</summary>
    public const int ActiveDays = 2;

    /// <summary>Fewer bomb hits than this say too little about the range.</summary>
    public const int MinimumBombHits = 10;

    /// <summary>
    /// The hits after which none is missing: those of <paramref name="newest"/>, the newest stored season with or without
    /// hits, and of the season right before it. Older hits would hide a season nobody read.
    /// </summary>
    public static IReadOnlyList<GuildRaidRecentHit> WithoutGap(IReadOnlyCollection<GuildRaidRecentHit> hits, int? newest) =>
        [.. hits.Where(hit => hit.Season >= newest - 1)];

    /// <summary>
    /// From when on the guild's hits hold everything a member did: since they are on the roster or made their first hit,
    /// whichever is earlier, but not before the hits begin. What they did in another guild before is unknown.
    /// </summary>
    public static DateTimeOffset KnownSince(
        DateTimeOffset memberSince, DateTimeOffset hitsBegin, DateTimeOffset? firstHit)
    {
        var onRoster = memberSince > hitsBegin ? memberSince : hitsBegin;
        return firstHit < onRoster ? firstHit.Value : onRoster;
    }

    /// <summary>What a bomb of the guild does, or null with fewer than <see cref="MinimumBombHits"/> hits to tell.</summary>
    public static GuildRaidBombDamage? BombDamageOf(IEnumerable<GuildRaidRecentHit> hits)
    {
        var bombs = hits.Where(hit => hit.DamageType == GuildRaidDamageType.Bomb).ToList();
        var survived = bombs.Where(hit => hit is { RemainingHp: > 0, DamageDealt: > 0 }).ToList();
        return survived.Count < MinimumBombHits
            ? null
            : new GuildRaidBombDamage(survived.Min(hit => hit.DamageDealt), bombs.Max(hit => hit.DamageDealt));
    }

    /// <summary>The players who made a hit in <paramref name="asOf"/>'s UTC hour of the day on at least
    /// <see cref="ActiveDays"/> days.</summary>
    public static IReadOnlySet<string> UsuallyActiveAt(IEnumerable<GuildRaidRecentHit> hits, DateTimeOffset asOf) =>
        hits.Where(hit => hit.At.UtcDateTime.Hour == asOf.UtcDateTime.Hour)
            .GroupBy(hit => hit.PlayerKey, StringComparer.Ordinal)
            .Where(player => player.Select(hit => hit.At.UtcDateTime.Date).Distinct().Count() >= ActiveDays)
            .Select(player => player.Key)
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Where <paramref name="season"/> stands at <paramref name="asOf"/>; null when the calendar can't tell.</summary>
    public static GuildRaidSeasonSoFar? SoFar(GuildRaidSeasonCalendar? calendar, int? season, DateTimeOffset asOf) =>
        calendar is null || season is not { } number
            ? null
            : new GuildRaidSeasonSoFar(
                number, calendar.StartsAt(number), calendar.EndsAt(number) < asOf ? calendar.EndsAt(number) : asOf);

    public static GuildRaidReadinessResponse Compute(
        IEnumerable<GuildRaidReadinessMember> members, DateTimeOffset asOf, DateTimeOffset? hitsObservedAt,
        GuildRaidBombDamage? bombDamage = null, GuildRaidSeasonSoFar? season = null)
    {
        var known = members.Select(member => (Member: member, Row: RowOf(member, asOf, hitsObservedAt is not null, season)))
            .ToList();
        var rows = known.Select(entry => entry.Row)
            .OrderBy(row => row.Player.Label is null)
            .ThenBy(row => row.Player.Label, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Player.PlayerId)
            .ToList();
        return new GuildRaidReadinessResponse(asOf, hitsObservedAt, TotalsOf(known, bombDamage, season, asOf), rows);
    }

    /// <summary>The rows and totals <paramref name="access"/> may read.</summary>
    public static GuildRaidReadinessResponse Shape(GuildRaidReadinessResponse full, GuildRaidAccess access) =>
        full with
        {
            Totals = access is GuildRaidAccess.WholeGuild or GuildRaidAccess.OwnAndAggregates or GuildRaidAccess.GuildAggregates
                ? full.Totals
                : null,
            Players = access switch
            {
                GuildRaidAccess.WholeGuild => full.Players,
                GuildRaidAccess.Own or GuildRaidAccess.OwnAndAggregates => [.. full.Players.Where(row => row.Player.IsCaller)],
                _ => [],
            },
        };

    private static GuildRaidReadinessRow RowOf(
        GuildRaidReadinessMember member, DateTimeOffset asOf, bool hitsKnown, GuildRaidSeasonSoFar? season)
    {
        // Only a verified claim says whose choice the opt-out is.
        var optedOut = member.Verified && member.OptedOut;
        // An opted-out player's figures are worked out for nobody but themselves.
        if (optedOut && !member.Player.IsCaller)
        {
            return new GuildRaidReadinessRow(
                member.Player, GuildRaidReadinessState.NotShared, null, null, null, null, member.CompIds);
        }

        var burned = hitsKnown ? BurnedOf(member, season) : null;
        var state = optedOut ? GuildRaidReadinessState.NotShared : GuildRaidReadinessState.Shared;
        // An unverified claim does not prove whose data the profile holds.
        if (!member.Verified
            || member.Sync is not { GuildRaid: { } guildRaid } sync
            || guildRaid.Tokens.RegenDelayInSeconds <= 0
            || guildRaid.BombTokens.RegenDelayInSeconds <= 0
            || sync.SyncedAt < asOf - MaxSyncAge)
        {
            return hitsKnown
                ? new GuildRaidReadinessRow(
                    member.Player, state, null, TokensFromHits(member, asOf), BombFromHits(member.Spends, asOf), burned,
                    member.CompIds)
                : new GuildRaidReadinessRow(
                    member.Player,
                    optedOut ? GuildRaidReadinessState.NotShared : GuildRaidReadinessState.NoData,
                    null, null, null, null, member.CompIds);
        }

        GuildRaidReadinessBucket Estimate(TokenBucketRecord bucket, GuildRaidDamageType spentBy) =>
            GuildRaidReadinessEstimator.Estimate(
                bucket, sync.SyncedAt, member.Spends.Where(spend => spend.DamageType == spentBy).Select(spend => spend.At), asOf);

        return new GuildRaidReadinessRow(
            member.Player,
            state,
            sync.SyncedAt,
            Estimate(guildRaid.Tokens, GuildRaidDamageType.Battle),
            Estimate(guildRaid.BombTokens, GuildRaidDamageType.Bomb),
            burned,
            member.CompIds);
    }

    private static GuildRaidBurnedTokens? BurnedOf(GuildRaidReadinessMember member, GuildRaidSeasonSoFar? season) =>
        season is null || member.KnownSince is not { } since || since >= season.Until
            ? null
            : GuildRaidReadinessEstimator.BurnedFromHits(
                since,
                member.Spends.Where(spend => spend.DamageType == GuildRaidDamageType.Battle).Select(spend => spend.At),
                season.From,
                season.Until,
                DefaultTokenSlots,
                TokenRegeneration);

    private static GuildRaidReadinessBucket TokensFromHits(GuildRaidReadinessMember member, DateTimeOffset asOf) =>
        GuildRaidReadinessEstimator.EstimateFromHits(
            member.KnownSince ?? asOf,
            member.Spends.Where(spend => spend.DamageType == GuildRaidDamageType.Battle).Select(spend => spend.At),
            asOf,
            DefaultTokenSlots,
            TokenRegeneration);

    /// <summary>A player holds one bomb at most, so the last <see cref="BombRegeneration"/> of hits decides it.</summary>
    private static GuildRaidReadinessBucket BombFromHits(
        IEnumerable<GuildRaidReadinessSpend> spends, DateTimeOffset asOf) =>
        GuildRaidReadinessEstimator.Estimate(
            new TokenBucketRecord { Current = 1, Max = 1, RegenDelayInSeconds = (int)BombRegeneration.TotalSeconds },
            asOf - BombRegeneration,
            spends.Where(spend => spend.DamageType == GuildRaidDamageType.Bomb).Select(spend => spend.At),
            asOf);

    private static GuildRaidReadinessTotals TotalsOf(
        List<(GuildRaidReadinessMember Member, GuildRaidReadinessRow Row)> known, GuildRaidBombDamage? bombDamage,
        GuildRaidSeasonSoFar? season, DateTimeOffset asOf)
    {
        var rows = known.ConvertAll(entry => entry.Row);
        // By state, not by figures: an opted-out caller's own row carries figures that must not count.
        var shared = rows.Where(row => row.State == GuildRaidReadinessState.Shared).ToList();
        var burned = shared.Select(row => row.Burned).OfType<GuildRaidBurnedTokens>().ToList();
        var notShared = rows.Count(row => row.State == GuildRaidReadinessState.NotShared);
        var noData = rows.Count(row => row.State == GuildRaidReadinessState.NoData);
        var bombs = known.Where(entry => entry.Row is { State: not GuildRaidReadinessState.NotShared, Bomb: not null }).ToList();
        var ready = bombs.Where(entry => entry.Row.Bomb!.Current > 0).ToList();
        var utc = asOf.ToUniversalTime();
        var hour = new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, 0, 0, TimeSpan.Zero);
        var slotsShared = shared.Sum(row => row.Tokens!.Max);
        var slotsNotShared = notShared * DefaultTokenSlots;
        var slotsNoData = noData * DefaultTokenSlots;
        return new GuildRaidReadinessTotals(
            rows.Count,
            shared.Count,
            notShared,
            noData,
            shared.Sum(row => row.Tokens!.Current),
            shared.Sum(row => row.Tokens!.AtMost),
            slotsShared + slotsNotShared + slotsNoData,
            slotsShared,
            slotsNotShared,
            slotsNoData,
            bombs.Count,
            ready.Count,
            shared.Count(row => row.Tokens!.Current >= row.Tokens.Max),
            ready.Count(entry => entry.Row.SyncedAt is null && !entry.Member.HasBombHit),
            bombDamage,
            season is null || burned.Count == 0
                ? null
                : new GuildRaidSeasonBurned(season.Season, burned.Sum(row => row.Least), burned.Sum(row => row.Most)),
            new GuildRaidActiveBombs(
                hour,
                hour.AddHours(1),
                bombs.Count(entry => entry.Member.UsuallyActiveNow),
                ready.Count(entry => entry.Member.UsuallyActiveNow)));
    }
}
