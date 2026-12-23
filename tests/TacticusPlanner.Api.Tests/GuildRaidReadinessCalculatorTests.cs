using TacticusPlanner.Api.Features.Guilds;
using TacticusPlanner.Domain.GuildRaids.Enums;
using TacticusPlanner.Domain.PlayerData.Chunks;

namespace TacticusPlanner.Api.Tests;

/// <summary>Readiness rows, totals and levels (spec: guild-raid-readiness).</summary>
public sealed class GuildRaidReadinessCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheFirstMatchingRuleDecidesTheState()
    {
        Assert.Equal(GuildRaidReadinessState.Shared, StateOf(Member()));
        Assert.Equal(GuildRaidReadinessState.NoData, StateOf(Member(verified: false, optedOut: true)));
        Assert.Equal(GuildRaidReadinessState.NotShared, StateOf(Member(optedOut: true) with { Sync = null }));
        Assert.Equal(GuildRaidReadinessState.NoData, StateOf(Member() with { Sync = null }));
        Assert.Equal(GuildRaidReadinessState.NoData, StateOf(Member() with { Sync = new(Now, null) }));
        Assert.Equal(GuildRaidReadinessState.NoData, StateOf(Member() with { Sync = Sync(tokenRegen: 0) }));
        Assert.Equal(GuildRaidReadinessState.NoData, StateOf(Member() with { Sync = Sync(bombRegen: 0) }));
        Assert.Equal(GuildRaidReadinessState.Shared, StateOf(Member() with { Sync = Sync(age: TimeSpan.FromDays(14)) }));
        Assert.Equal(GuildRaidReadinessState.NoData,
            StateOf(Member() with { Sync = Sync(age: TimeSpan.FromDays(14) + TimeSpan.FromSeconds(1)) }));
    }

    [Fact]
    public void OnlyASharedRowAndTheCallersOwnCarryFigures()
    {
        AssertFigures(true, RowOf(Member()));
        AssertFigures(false, RowOf(Member(verified: false)));
        AssertFigures(false, RowOf(Member(optedOut: true)));

        var own = RowOf(Member(optedOut: true, isCaller: true));
        Assert.Equal(GuildRaidReadinessState.NotShared, own.State);
        AssertFigures(true, own);
        var ownWithoutData = RowOf(Member(optedOut: true, isCaller: true) with { Sync = null });
        Assert.Equal(GuildRaidReadinessState.NotShared, ownWithoutData.State);
        AssertFigures(false, ownWithoutData);
    }

    [Fact]
    public void BattlesSpendTokensAndBombHitsSpendBombs()
    {
        var synced = Member() with { Sync = Sync(age: TimeSpan.FromHours(2)) };
        var at = Now.AddHours(-1);

        var bombed = RowOf(synced with { Spends = [new(at, GuildRaidDamageType.Bomb)] });
        Assert.Equal((3, 0), (bombed.Tokens!.Current, bombed.Bomb!.Current));
        var fought = RowOf(synced with { Spends = [new(at, GuildRaidDamageType.Battle)] });
        Assert.Equal((2, 1), (fought.Tokens!.Current, fought.Bomb!.Current));
    }

    [Fact]
    public void WithoutASyncTheLastBombHitDecidesTheBomb()
    {
        var unlinked = Member(verified: false);
        GuildRaidReadinessBucket? BombAfter(params double[] hoursAgo) => RowOf(
            unlinked with { Spends = [.. hoursAgo.Select(hours => new GuildRaidReadinessSpend(Now.AddHours(-hours), GuildRaidDamageType.Bomb))] },
            hitsObservedAt: Now).Bomb;

        Assert.Equal(new GuildRaidReadinessBucket(1, 1, 1, null, 64_800), BombAfter());
        Assert.Equal(new GuildRaidReadinessBucket(0, 0, 1, Now.AddHours(13), 64_800), BombAfter(30, 5));
        Assert.Equal(1, BombAfter(18)!.Current);

        // A battle spends no bomb.
        var fought = RowOf(unlinked with { Spends = [new(Now.AddHours(-1), GuildRaidDamageType.Battle)] }, hitsObservedAt: Now);
        Assert.Equal((GuildRaidReadinessState.Shared, 1), (fought.State, fought.Bomb!.Current));
        Assert.Null(fought.SyncedAt);

        // A stale sync falls back to the hits; without hits ever read, nothing is known.
        Assert.NotNull(RowOf(Member() with { Sync = Sync(age: TimeSpan.FromDays(15)) }, hitsObservedAt: Now).Bomb);
        Assert.Null(RowOf(unlinked).Bomb);
    }

    [Fact]
    public void WithoutASyncTheHitsTellTheTokens()
    {
        GuildRaidReadinessSpend Battle(double hoursAgo) => new(Now.AddHours(-hoursAgo), GuildRaidDamageType.Battle);
        var known = Member(verified: false) with { KnownSince = Now.AddDays(-5), Spends = [Battle(30), Battle(5)] };

        // Full after five days less 30 hours, so both ends agree: 2 left at −30 h, 3 at −18 h, 2 at −5 h.
        var row = RowOf(known, hitsObservedAt: Now);
        Assert.Equal((GuildRaidReadinessState.Shared, null), (row.State, row.SyncedAt));
        Assert.Equal(new GuildRaidReadinessBucket(2, 2, 3, Now.AddHours(7), 43_200), row.Tokens);

        // On the roster for an hour: anything is possible.
        var joined = Member(verified: false) with { KnownSince = Now.AddHours(-1) };
        var totals = GuildRaidReadinessCalculator.Compute([known, joined], Now, Now).Totals!;
        Assert.Equal((2, 5, 6, 0), (totals.TokensHeld, totals.TokensHeldAtMost, totals.TokenSlotsShared, totals.CappedPlayers));

        // A stale sync falls back to the hits; a usable one wins over them.
        Assert.Equal(2, RowOf(known with { Verified = true, Sync = Sync(age: TimeSpan.FromDays(15)) }, Now).Tokens!.Current);
        Assert.Equal(0, RowOf(known with { Verified = true, Sync = Sync(tokens: 0) }, Now).Tokens!.Current);
        Assert.Null(RowOf(Member(optedOut: true) with { Sync = null, KnownSince = Now.AddDays(-5) }, Now).Tokens);
    }

    [Fact]
    public void BurnedTokensCountInTheSeasonAndNotForAnOptedOutPlayer()
    {
        var season = new GuildRaidSeasonSoFar(116, Now.AddDays(-2), Now);
        // Known long enough to be full when the season started, and never hit: 48 hours at the maximum.
        var idle = Member() with { KnownSince = Now.AddDays(-10) };
        var optedOut = Member(optedOut: true) with { KnownSince = Now.AddDays(-10) };
        var ownOptedOut = Member(optedOut: true, isCaller: true) with { KnownSince = Now.AddDays(-10) };
        GuildRaidReadinessResponse Of(params GuildRaidReadinessMember[] members) =>
            GuildRaidReadinessCalculator.Compute(members, Now, Now, null, season);

        Assert.Equal(new GuildRaidBurnedTokens(4, 4), Of(idle).Players[0].Burned);
        Assert.Null(Of(optedOut).Players[0].Burned);
        Assert.Equal(new GuildRaidBurnedTokens(4, 4), Of(ownOptedOut).Players[0].Burned);
        Assert.Equal(new GuildRaidSeasonBurned(116, 8, 8), Of(idle, idle, ownOptedOut).Totals!.Burned);
        // Nobody's hits tell, or the calendar doesn't.
        Assert.Null(Of(Member()).Totals!.Burned);
        Assert.Null(GuildRaidReadinessCalculator.Compute([idle], Now, Now).Totals!.Burned);
        // Joined after the season ended.
        Assert.Null(GuildRaidReadinessCalculator.Compute(
            [idle with { KnownSince = Now }], Now, Now, null, season with { Until = Now.AddHours(-1) }).Players[0].Burned);
    }

    [Fact]
    public void ASeasonCountsUntilItsEnd()
    {
        var calendar = new GuildRaidSeasonCalendar(Now.AddDays(-20), 115, 14, 13);
        Assert.Equal(new GuildRaidSeasonSoFar(115, Now.AddDays(-20), Now.AddDays(-7)), GuildRaidReadinessCalculator.SoFar(calendar, 115, Now));
        Assert.Equal(new GuildRaidSeasonSoFar(116, Now.AddDays(-6), Now), GuildRaidReadinessCalculator.SoFar(calendar, 116, Now));
        Assert.Null(GuildRaidReadinessCalculator.SoFar(null, 116, Now));
        Assert.Null(GuildRaidReadinessCalculator.SoFar(calendar, null, Now));
    }

    [Fact]
    public void HitsCountFromJoiningAndOnlyWithoutAMissingSeason()
    {
        var begin = Now.AddDays(-10);
        Assert.Equal(begin, GuildRaidReadinessCalculator.KnownSince(Now.AddDays(-90), begin, null));
        Assert.Equal(Now.AddDays(-2), GuildRaidReadinessCalculator.KnownSince(Now.AddDays(-2), begin, null));
        // Hit before the roster was read, so they were already here.
        Assert.Equal(Now.AddDays(-3), GuildRaidReadinessCalculator.KnownSince(Now.AddDays(-2), begin, Now.AddDays(-3)));

        GuildRaidRecentHit In(int season) => new(season, "a", Now, GuildRaidDamageType.Battle, 1, 1);
        Assert.Equal([In(114), In(115)], GuildRaidReadinessCalculator.WithoutGap([In(114), In(115)], 115));
        Assert.Equal([In(115)], GuildRaidReadinessCalculator.WithoutGap([In(113), In(115)], 115));
        // The newest season is stored without a hit yet: the one before it still counts, an older one does not.
        Assert.Equal([In(114)], GuildRaidReadinessCalculator.WithoutGap([In(114)], 115));
        Assert.Empty(GuildRaidReadinessCalculator.WithoutGap([In(113)], 115));
        Assert.Empty(GuildRaidReadinessCalculator.WithoutGap([], null));
    }

    [Fact]
    public void AnOptedOutPlayersBombStaysHiddenEvenThoughTheHitsTellIt()
    {
        var members = new[] { Member(optedOut: true) with { Sync = null }, Member(verified: false) };

        var seen = GuildRaidReadinessCalculator.Compute(members, Now, Now);

        Assert.Null(seen.Players.Single(row => row.State == GuildRaidReadinessState.NotShared).Bomb);
        Assert.Equal((1, 1), (seen.Totals!.BombPlayers, seen.Totals.BombsReady));
        Assert.NotNull(RowOf(Member(optedOut: true, isCaller: true) with { Sync = null }, hitsObservedAt: Now).Bomb);
    }

    [Fact]
    public void ActiveAndAssumedBombsCountOnlyWhatIsKnownAndShared()
    {
        var spent = new GuildRaidReadinessSpend(Now.AddHours(-1), GuildRaidDamageType.Bomb);
        var unlinked = Member(verified: false) with { HasBombHit = true, UsuallyActiveNow = true };
        var totals = GuildRaidReadinessCalculator.Compute(
            [
                unlinked,
                unlinked with { Spends = [spent] },
                unlinked with { UsuallyActiveNow = false },
                unlinked with { HasBombHit = false },
                // A sync says there is a bomb, so nothing is assumed.
                Member() with { UsuallyActiveNow = true },
                Member(optedOut: true) with { UsuallyActiveNow = true },
            ],
            Now.AddMinutes(25), Now).Totals!;

        Assert.Equal((5, 4, 1), (totals.BombPlayers, totals.BombsReady, totals.BombsAssumed));
        Assert.Equal(new GuildRaidActiveBombs(Now, Now.AddHours(1), 4, 3), totals.ActiveNow);
    }

    [Fact]
    public void APlayerIsUsuallyActiveAfterHitsInThatHourOnTwoDays()
    {
        GuildRaidRecentHit At(string player, double days, int minutes) =>
            new(1, player, Now.AddDays(-days).AddMinutes(minutes), GuildRaidDamageType.Battle, 1, 1);

        var active = GuildRaidReadinessCalculator.UsuallyActiveAt(
            [
                At("twoDays", 1, 0), At("twoDays", 9, 59),
                At("oneDay", 1, 5), At("oneDay", 1, 50),
                At("nextHour", 1, 60), At("nextHour", 2, 60),
            ],
            Now.AddMinutes(30));

        Assert.Equal(["twoDays"], active);
    }

    [Fact]
    public void AKillingBombCountsForTheHighestDamageOnly()
    {
        GuildRaidRecentHit Bomb(int damage, int remaining = 1) => new(1, "a", Now, GuildRaidDamageType.Bomb, damage, remaining);
        var ten = Enumerable.Range(0, 10).Select(index => Bomb(1_000 + (index * 100))).ToList();
        var battle = new GuildRaidRecentHit(1, "a", Now, GuildRaidDamageType.Battle, 7, 1);

        Assert.Equal(new GuildRaidBombDamage(1_000, 1_950),
            GuildRaidReadinessCalculator.BombDamageOf([.. ten, Bomb(5, remaining: 0), Bomb(1_950, remaining: 0), battle]));
        Assert.Null(GuildRaidReadinessCalculator.BombDamageOf([.. ten.Take(9), Bomb(5, remaining: 0)]));
    }

    [Fact]
    public void TotalsWorkedExample()
    {
        // 21 share: 10 capped (30), 11 with 1 each (11) = 41 tokens.
        var members = Enumerable.Range(0, 10).Select(_ => Member())
            .Concat(Enumerable.Range(0, 11).Select(_ => Member() with { Sync = Sync(tokens: 1, bombs: 0) }))
            .Append(Member(optedOut: true))
            .Append(Member(verified: false))
            .Append(Member() with { Sync = null });

        var totals = GuildRaidReadinessCalculator.Compute(members, Now, null, new(14_349, 18_955)).Totals;

        Assert.Equal(new GuildRaidReadinessTotals(
            Members: 24, SharedPlayers: 21, NotSharedPlayers: 1, NoDataPlayers: 2, TokensHeld: 41, TokensHeldAtMost: 41,
            TokenSlots: 72,
            TokenSlotsShared: 63, TokenSlotsNotShared: 3, TokenSlotsNoData: 6, BombPlayers: 21, BombsReady: 10, CappedPlayers: 10,
            BombsAssumed: 0, BombDamage: new(14_349, 18_955), Burned: null, ActiveNow: new(Now, Now.AddHours(1), 0, 0)), totals);
    }

    [Fact]
    public void AnOptedOutCallerDoesNotCountInTheTotals()
    {
        var seen = GuildRaidReadinessCalculator.Compute([Member(), Member(optedOut: true)], Now, null).Totals;
        var own = GuildRaidReadinessCalculator.Compute([Member(), Member(optedOut: true, isCaller: true)], Now, null).Totals;

        Assert.Equal(seen, own);
    }

    [Fact]
    public void RowsGoByLabelThenId()
    {
        var (low, high) = (Guid.Parse("00000000-0000-0000-0000-000000000001"), Guid.Parse("00000000-0000-0000-0000-000000000002"));
        GuildRaidReadinessMember Named(string? label, Guid id) => Member() with { Player = new(id, label, false, false) };

        var rows = GuildRaidReadinessCalculator.Compute(
            [Named(null, low), Named("beta", high), Named("Beta", low), Named("Alpha", high)], Now, null).Players;

        Assert.Equal([("Alpha", high), ("Beta", low), ("beta", high), (null, low)],
            rows.Select(row => (row.Player.Label, row.Player.PlayerId)));
    }

    [Theory]
    [InlineData(GuildRaidAccess.WholeGuild, 2, true)]
    [InlineData(GuildRaidAccess.OwnAndAggregates, 1, true)]
    [InlineData(GuildRaidAccess.GuildAggregates, 0, true)]
    [InlineData(GuildRaidAccess.Own, 1, false)]
    [InlineData(GuildRaidAccess.None, 0, false)]
    public void TheLevelDecidesRowsAndTotals(GuildRaidAccess access, int rows, bool totals)
    {
        var full = GuildRaidReadinessCalculator.Compute([Member(), Member(isCaller: true)], Now, Now);

        var shaped = GuildRaidReadinessCalculator.Shape(full, access);

        Assert.Equal(rows, shaped.Players.Count);
        Assert.True(rows != 1 || shaped.Players[0].Player.IsCaller);
        Assert.Equal(totals ? full.Totals : null, shaped.Totals);
        Assert.Equal((Now, (DateTimeOffset?)Now), (shaped.AsOf, shaped.HitsObservedAt));
    }

    private static void AssertFigures(bool present, GuildRaidReadinessRow row) =>
        Assert.Equal((present, present, present), (row.SyncedAt is not null, row.Tokens is not null, row.Bomb is not null));

    private static GuildRaidReadinessState StateOf(GuildRaidReadinessMember member) => RowOf(member).State;

    private static GuildRaidReadinessRow RowOf(GuildRaidReadinessMember member, DateTimeOffset? hitsObservedAt = null) =>
        Assert.Single(GuildRaidReadinessCalculator.Compute([member], Now, hitsObservedAt).Players);

    private static GuildRaidReadinessMember Member(bool verified = true, bool optedOut = false, bool isCaller = false) =>
        new(new GuildRaidPlayerRef(Guid.NewGuid(), "Player", isCaller, false), verified, optedOut, Sync(), [], []);

    private static GuildRaidReadinessSync Sync(
        TimeSpan age = default, int tokens = 3, int bombs = 1, int tokenRegen = 43_200, int bombRegen = 64_800) =>
        new(Now - age, new GuildRaidTokensRecord
        {
            Tokens = new() { Current = tokens, Max = 3, NextTokenInSeconds = tokens < 3 ? 60 : 0, RegenDelayInSeconds = tokenRegen },
            BombTokens = new() { Current = bombs, Max = 1, NextTokenInSeconds = bombs < 1 ? 60 : 0, RegenDelayInSeconds = bombRegen },
        });
}
