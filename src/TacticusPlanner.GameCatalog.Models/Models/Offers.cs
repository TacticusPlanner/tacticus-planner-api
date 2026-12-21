namespace TacticusPlanner.GameCatalog.Models;

// ---- curated price rules (compile-time only, Data/curated/blackstone-prices.json) ------------------

/// <summary>
/// The curated Blackstone price list: one record holding the ordered <see cref="Rules"/>. The first rule whose
/// pattern matches a whole reward type prices it. Never served; the <c>offers</c> dataset carries the prices.
/// </summary>
public sealed record GameCatalogBlackstonePrices(IReadOnlyList<GameCatalogBlackstonePriceRule> Rules);

/// <summary>
/// One price rule: <see cref="Pattern"/> is a regular expression matched against the whole reward type;
/// <see cref="Bs"/> is Blackstone per unit (null when <see cref="Basis"/> is <c>unpriced</c>); <see cref="Per"/>
/// <c>unlockShard</c> multiplies it by the unlock shard cost of the unit captured by the pattern's <c>unit</c> group.
/// <see cref="Source"/> says where the price comes from (documentation only).
/// </summary>
public sealed record GameCatalogBlackstonePriceRule(
    string Pattern,
    double? Bs,
    string Basis,
    string? Per,
    string? Source);

/// <summary>Price bases of a priced reward (<see cref="GameCatalogOfferReward.Basis"/>).</summary>
public static class GameCatalogOfferPriceBasis
{
    public const string Market = "market";
    public const string Projected = "projected";
    public const string Currency = "currency";
    public const string Chest = "chest";
    public const string DropTable = "dropTable";
    public const string Unpriced = "unpriced";
    public const string Unknown = "unknown";

    /// <summary>The bases a curated rule may name.</summary>
    public static readonly IReadOnlyList<string> RuleBases = [Market, Projected, Currency, Unpriced];
}

/// <summary>Event kinds an offer can belong to (<see cref="GameCatalogOffer.EventKind"/>).</summary>
public static class GameCatalogOfferEventKinds
{
    public const string HeroReleaseEvent = "heroReleaseEvent";
    public const string QuestEvent = "questEvent";
    public const string BattlePass = "battlePass";
}

// ---- served shape ----------------------------------------------------------------------------------

/// <summary>
/// One offer, its rewards priced in Blackstone: a real-money product of the datamine
/// <c>shop/realMoneyProducts.json</c> (<see cref="Cost"/> null), a product of <c>shop/products.json</c> bought with
/// Blackstone, an event currency or loyalty currency, or given free (<see cref="Cost"/> set,
/// <see cref="PriceUsdCents"/> 0), or a battle pass's free track (<c>product_bp_&lt;number&gt;_free</c>, cost
/// <see cref="GameCatalogOfferCost.Free"/>). <see cref="EventNumber"/> is the event's <c>trackingEventNumber</c>
/// when the product id names one (<see cref="EventKind"/>), <see cref="EventWeek"/> the week of a Hero Release
/// Event offer. <see cref="ValueBs"/> sums the priced rewards at the midpoint of their amount.
/// </summary>
public sealed record GameCatalogOffer(
    string Id,
    string Category,
    int PriceUsdCents,
    string? EventKind,
    int? EventNumber,
    int? EventWeek,
    IReadOnlyList<GameCatalogOfferReward> Rewards,
    double ValueBs,
    GameCatalogOfferCost? Cost = null);

/// <summary>
/// What an offer that is not sold for real money costs: <see cref="Amount"/> of the game currency
/// <see cref="Type"/> (<c>gems</c> is Blackstone), and that cost in Blackstone (<see cref="Bs"/>, null when the
/// currency has no price). An amount of 0 is a free offer; <see cref="Free"/> names an offer with no currency at all.
/// </summary>
public sealed record GameCatalogOfferCost(string Type, int Amount, double? Bs)
{
    /// <summary>The <see cref="Type"/> of an offer given with no currency (a battle pass's free track).</summary>
    public const string Free = "free";
}

/// <summary>
/// One reward of an offer: <see cref="Type"/> as the game names it, its amount range, its Blackstone price per unit
/// (<see cref="Bs"/>, null when unpriced) and the <see cref="Basis"/> of that price. <see cref="Via"/> names the bonus
/// reward this one was expanded from (<c>lhe_bundle_bonus</c>, <c>battlePassPremium</c>,
/// <c>battlePassExtraPremium</c>, battlePassFree, or a <c>subscription_*</c> id), else null. <see cref="Icon"/> is the
/// game's icon for a reward that is a drop table (its <c>icon</c> in <c>loot/dropTables.json</c>, a sprite under the
/// datamine's <c>droptables/</c>), else null. <see cref="Days"/> is set on a subscription's daily delivery: the amount is
/// the total over all <see cref="Days"/> days, so one day pays <see cref="Min"/> / <see cref="Days"/>.
/// </summary>
public sealed record GameCatalogOfferReward(
    string Type,
    int Min,
    int Max,
    double? Bs,
    string Basis,
    string? Via,
    string? Icon,
    int? Days = null);
