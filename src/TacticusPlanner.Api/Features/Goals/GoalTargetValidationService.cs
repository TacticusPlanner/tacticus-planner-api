using Microsoft.EntityFrameworkCore;
using TacticusPlanner.Domain.Goals;
using TacticusPlanner.Domain.PlayerData;
using TacticusPlanner.Domain.PlayerData.Chunks;
using TacticusPlanner.Domain.Profiles;
using TacticusPlanner.GameCatalog;
using TacticusPlanner.GameCatalog.Models;
using TacticusPlanner.GameDomain;
using TacticusPlanner.Persistence;

namespace TacticusPlanner.Api.Features.Goals;

/// <summary>The caller's synced character and Machine of War for one catalog id (each null when not owned).</summary>
public readonly record struct PlayerUnits(PlayerCharacterRecord? Character, PlayerMowRecord? Mow);

public sealed class GoalTargetValidationService(PlannerDbContext db, IGameCatalogProvider catalog)
{
    /// <summary>Range groups must match the unit kind and stay on the ladder. Rank: <c>0 &lt;= start &lt; end &lt;=
    /// Adamantine3</c>. Ability track: <c>1 &lt;= start &lt; end &lt;= recipeRows + 1</c> (one recipe row per
    /// level transition). Ranges never narrow which upgrade ids are relevant.</summary>
    private string? ValidateUpgradeRanges(UpgradeTargetRequest upgrade, GoalEntityType entityType, string entityId)
    {
        if (entityType == GoalEntityType.Character)
        {
            if (upgrade.ActiveRange is not null || upgrade.PassiveRange is not null)
                return "A Character upgrade goal accepts only a rank range.";
            if (upgrade.RankRange is { } rank
                && (rank.Start < 0 || rank.Start >= rank.End || rank.End > (int)UnitRank.Adamantine3))
                return "The upgrade rankRange must satisfy 0 <= start < end within the rank ladder.";
            return null;
        }

        if (upgrade.RankRange is not null)
            return "A Machine of War upgrade goal accepts only activeRange and passiveRange.";
        var mow = catalog.Current.MowList.First(item => item.Id == entityId);
        if (AbilityRangeError(upgrade.ActiveRange, mow.PrimaryAbility.Recipes.Count) is { } active)
            return $"The upgrade activeRange {active}";
        if (AbilityRangeError(upgrade.PassiveRange, mow.SecondaryAbility.Recipes.Count) is { } passive)
            return $"The upgrade passiveRange {passive}";
        return null;
    }

    /// <summary>A Rank target is above its effective start (the higher of its start and
    /// <paramref name="current"/>) when its rank is higher, or when it stays on that rank but names more of
    /// the rank's own upgrade slots than the start holds — e.g. Diamond3 to Diamond3 plus its top row.</summary>
    private static bool RankEndAboveStart(RankTargetRequest rank, int current)
    {
        var floor = Math.Max(rank.Start, current);
        if (rank.End != floor) return rank.End > floor;
        var startSlots = rank.Start == floor
            ? RankTargetKey.Slots(rank.Start, rank.StartPointFive, rank.StartAppliedUpgrades)
            : 0;
        return RankTargetKey.Slots(rank.End, rank.EndPointFive, rank.EndAppliedUpgrades) > startSlots;
    }

    /// <summary>The ability-level cap at <paramref name="progression"/>. A Mythic Machine of War goes up to the
    /// catalog's cost ladder, which predicts levels past the game's 60 (they show as unconfirmed); characters and
    /// lower rarities keep the game's cap.</summary>
    private int AbilityCap(GoalEntityType entityType, UnitProgression progression)
    {
        var cap = ProgressionRules.AbilityCapForProgression(progression);
        return entityType == GoalEntityType.Mow && ProgressionRules.RarityFor(progression) == "Mythic"
            ? Math.Max(cap, catalog.Current.MowUpgradeCostViews.Max(rung => rung.Level))
            : cap;
    }

    private static string? AbilityRangeError(UpgradeRangeRequest? range, int recipeRows) =>
        range is { } r && (r.Start < 1 || r.Start >= r.End || r.End > recipeRows + 1)
            ? $"must satisfy 1 <= start < end <= {recipeRows + 1} for this unit."
            : null;

    /// <summary>Returns an error message when the target is invalid, or null when it's valid.
    /// <paramref name="effectiveProgressionFloor"/> is the highest Ascension target, within the same
    /// creation request, among the specs this goal declares a dependency on (see
    /// `fix-goal-ability-cap-effective-progression`) — every progression-derived cap is evaluated against
    /// the higher of the unit's live progression and this floor, so a target that is only reachable after
    /// an accompanying Ascension goal is not rejected. Single-goal creation and updates pass nothing, so a
    /// missing live progression still falls back to the top of the ladder exactly as before; only a caller
    /// that supplies a floor gets the narrower "no live data -> floor only" behavior (see design.md's
    /// Risks). <paramref name="againstBaseline"/> is the in-place target edit mode
    /// (<c>edit-goal-targets-in-place</c>): the request's start values are the goal's persisted baseline, and
    /// every "above the effective start" check compares against that baseline
    /// instead of the unit's live synced progress, so a target already reached in player data is still a valid
    /// (zero-need) target, and an Ability target is bounded by the highest ability level instead of the unit's
    /// current rarity cap. Catalog, entity-type and shape rules are unchanged.</summary>
    public async Task<string?> ValidateAsync(
        ProfileId profileId,
        GoalEntityType entityType,
        string entityId,
        GoalType goalType,
        CreateGoalConfigRequest config,
        CancellationToken ct,
        UnitProgression? effectiveProgressionFloor = null,
        bool againstBaseline = false) =>
        Validate(
            await LoadUnitsAsync(profileId, entityId, ct),
            entityType,
            entityId,
            goalType,
            config,
            effectiveProgressionFloor,
            againstBaseline);

    /// <summary>Reads only the targeted character and Machine of War out of the player-data snapshot (the
    /// owned JSON collections are filtered in SQL) instead of materializing the whole 11-column row.</summary>
    public async Task<PlayerUnits> LoadUnitsAsync(ProfileId profileId, string entityId, CancellationToken ct)
    {
        var unitId = UnitId.From(entityId);
        return await db.PlayerDataSnapshots.AsNoTracking()
            .Where(item => item.Id == profileId)
            .Select(item => new PlayerUnits(
                item.Characters.FirstOrDefault(unit => unit.UnitId == unitId),
                item.Mows.FirstOrDefault(unit => unit.UnitId == unitId)))
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>The spec a goal is created from: its config with older starts raised, and, when one was, a snapshot
    /// that matches them. The material lists sent with it cover levels the unit already has and the API doesn't
    /// calculate them, so they are dropped (as for an imported V1 goal).</summary>
    public static CombinedGoalSpec RaiseStarts(CombinedGoalSpec spec, PlayerUnits units)
    {
        var config = RaiseStarts(spec.Config, units);
        if (config == spec.Config)
            return spec;

        var unit = (PlayerBaseUnitRecord?)units.Character ?? units.Mow;
        return spec with
        {
            Config = config,
            Snapshot = spec.Snapshot is null ? null : new CreateGoalSnapshotRequest(
                units.Character?.Rank,
                unit?.ProgressionIndex,
                unit?.Abilities.ElementAtOrDefault(0)?.Level,
                unit?.Abilities.ElementAtOrDefault(1)?.Level),
        };
    }

    /// <summary>The config a goal is created with: a start below the unit's current synced level is raised to it.
    /// The client fills its starts from the roster it cached, which can be older than the one stored here (another
    /// device or the Link app synced since). An ability track the goal leaves alone keeps its end at the raised
    /// start.</summary>
    private static CreateGoalConfigRequest RaiseStarts(CreateGoalConfigRequest config, PlayerUnits units)
    {
        var unit = (PlayerBaseUnitRecord?)units.Character ?? units.Mow;
        return config with
        {
            Rank = config.Rank is { } rank && units.Character is { } character && rank.Start < (int)character.Rank
                ? rank with { Start = (int)character.Rank, StartPointFive = false, StartAppliedUpgrades = 0 }
                : config.Rank,
            Progression = config.Progression is { } progression && unit is not null
                && progression.Start < unit.ProgressionIndex
                ? progression with { Start = unit.ProgressionIndex }
                : config.Progression,
            Ability = config.Ability is { } ability ? RaiseStart(ability, unit) : null,
        };
    }

    private static AbilityTargetRequest RaiseStart(AbilityTargetRequest ability, PlayerBaseUnitRecord? unit)
    {
        var (activeStart, activeEnd) = RaiseTrack(ability.ActiveStart, ability.ActiveEnd, unit?.Abilities.ElementAtOrDefault(0));
        var (passiveStart, passiveEnd) = RaiseTrack(ability.PassiveStart, ability.PassiveEnd, unit?.Abilities.ElementAtOrDefault(1));
        return new AbilityTargetRequest(activeStart, activeEnd, passiveStart, passiveEnd);
    }

    private static (int Start, int End) RaiseTrack(int start, int end, PlayerUnitAbilityRecord? current) =>
        current is not null && start < current.Level
            ? (current.Level, Math.Max(end, current.Level))
            : (start, end);

    /// <summary><see cref="ValidateAsync"/> for a caller that already resolved <paramref name="units"/> (a combined
    /// create resolves the roster once for all of its specs).</summary>
    public string? Validate(
        PlayerUnits units,
        GoalEntityType entityType,
        string entityId,
        GoalType goalType,
        CreateGoalConfigRequest config,
        UnitProgression? effectiveProgressionFloor = null,
        bool againstBaseline = false)
    {
        var character = catalog.Current.CharacterViews.FirstOrDefault(item => item.Id == entityId);
        var mow = catalog.Current.MowList.FirstOrDefault(item => item.Id == entityId);
        if (entityType == GoalEntityType.Character && character is null
            || entityType == GoalEntityType.Mow && mow is null)
        {
            return "The selected unit is not present in the Game Catalog.";
        }

        var playerCharacter = units.Character;
        var playerUnit = (PlayerBaseUnitRecord?)playerCharacter ?? units.Mow;

        // Rank is the only goal type tied to one entity type (Character only; Machines of War have no
        // rank ladder). Unlock/Ascension/Ability/Upgrade are valid for a Character or a Mow — checked once
        // up front so every branch below can assume the pairing already makes sense.
        var entityTypeMismatch = (goalType, entityType) switch
        {
            (GoalType.Rank, not GoalEntityType.Character) => true,
            _ => false,
        };
        if (entityTypeMismatch)
            return "This goal type is not valid for the selected entity type.";

        if (config.Upgrade is not null && goalType != GoalType.Upgrade)
            return "Only an Upgrade goal takes an upgrade target.";

        if (ValidateFarmingLocationOverride(goalType, entityId, config.FarmingLocationIds?.Select(id => id.Value).ToList())
            is { } farmingError)
        {
            return farmingError;
        }

        if (goalType == GoalType.Unlock)
        {
            // A character needs a way to farm its regular shards. A Machine of War has no shard nodes in
            // the catalog, so any MoW the account doesn't own can get an Unlock goal (the create sheet
            // offers it the same way).
            if (entityType == GoalEntityType.Character && !catalog.Current.IsUnlockEligible(entityId))
                return "Unlock is unavailable because the catalog has no campaign shard node or shop shard offer for this character.";
            if (playerUnit is not null) return "The selected unit is already unlocked.";
        }

        if (goalType == GoalType.Rank)
        {
            if (config.Rank is null) return "Rank requires a character rank target.";
            var current = againstBaseline ? config.Rank.Start : (int?)playerCharacter?.Rank ?? config.Rank.Start;
            if (!RankEndAboveStart(config.Rank, current) || config.Rank.End > (int)UnitRank.Adamantine3)
                return "The target rank must be above the effective starting rank and within the rank ladder.";
        }

        if (goalType == GoalType.Ascension)
        {
            if (config.Progression is null) return "Ascension requires a progression target.";
            var start = (int)config.Progression.Start;
            var end = (int)config.Progression.End;
            var current = againstBaseline ? start : (int?)playerUnit?.ProgressionIndex ?? start;
            if (end <= Math.Max(start, current)) return "The target progression must be above the effective start.";
        }

        if (goalType == GoalType.Ability)
        {
            if (config.Ability is null) return "Ability requires an ability target.";
            var ability = againstBaseline ? config.Ability : RaiseStart(config.Ability, playerUnit);
            if (ability.ActiveEnd <= ability.ActiveStart && ability.PassiveEnd <= ability.PassiveStart)
                return "At least one ability target must be above its effective start.";
            // A target edit is only bounded by the highest ability level, not the unit's current rarity
            // cap: the owner may plan levels that need a future Ascension (as V1 allowed), and the goal
            // just shows them as capped by rarity until the unit ascends.
            if (againstBaseline)
            {
                var max = AbilityCap(entityType, UnitProgression.MythicMythicWings);
                if (config.Ability.ActiveEnd > max || config.Ability.PassiveEnd > max)
                    return $"Ability targets cannot exceed the maximum level of {max}.";
            }
            else
            {
                var liveProgression = playerUnit?.ProgressionIndex;
                var effectiveProgression = effectiveProgressionFloor is { } floor
                    ? (UnitProgression)Math.Max((int)(liveProgression ?? floor), (int)floor)
                    : liveProgression ?? UnitProgression.MythicMythicWings;
                var cap = AbilityCap(entityType, effectiveProgression);
                if (config.Ability.ActiveEnd > cap || config.Ability.PassiveEnd > cap)
                    return $"Ability targets cannot exceed the current rarity cap of {cap}.";
            }
        }

        if (goalType == GoalType.Upgrade)
        {
            if (config.Upgrade is not { Targets.Count: > 0 })
                return "Upgrade requires at least one target.";
            var relevant = entityType == GoalEntityType.Character
                ? catalog.Current.CharacterRelevantUpgradeIds(entityId)
                : catalog.Current.MowRelevantUpgradeIds(entityId);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var target in config.Upgrade.Targets)
            {
                if (target.Quantity <= 0) return "Every upgrade target quantity must be positive.";
                if (!seen.Add(target.UpgradeId)) return "Upgrade targets must use unique upgrade ids.";
                if (!relevant.Contains(target.UpgradeId))
                    return "An upgrade target is not relevant to the selected unit's own requirements.";
            }

            if (ValidateUpgradeRanges(config.Upgrade, entityType, entityId) is { } rangeError)
                return rangeError;
        }

        if (AcquisitionSourceRules.SemanticError(
                config.AcquisitionSources,
                goalType,
                entityType,
                RegularShardBattleIds(character),
                MythicShardBattleIds(character),
                catalog.Current.ShopViews.Select(shop => shop.Id).ToHashSet(StringComparer.Ordinal))
            is { } acquisitionError)
        {
            return acquisitionError;
        }

        var strategy = config.FarmingStrategy ?? FarmingStrategy.TotalUpgrades;
        if (strategy != FarmingStrategy.TotalUpgrades
            && goalType != GoalType.Rank
            && !(goalType == GoalType.Ability && entityType == GoalEntityType.Mow))
            return "Farming strategy is supported only for Character Rank and Machine of War Ability goals.";

        if (config.ManualXp && !SupportsManualXp(goalType, entityType))
            return ManualXpUnsupported;

        return null;
    }

    internal const string ManualXpUnsupported =
        "Manually farmed XP is supported only for Character Rank and Ability goals.";

    /// <summary>Whether a goal needs XP levels, so it can be marked as levelled without XP books.</summary>
    internal static bool SupportsManualXp(GoalType goalType, GoalEntityType entityType) =>
        entityType == GoalEntityType.Character && goalType is GoalType.Rank or GoalType.Ability;

    /// <summary>Re-validates an acquisition-source set against the same catalog rules
    /// <see cref="ValidateAsync"/> applies at creation — used by the update endpoint.</summary>
    public string? ValidateAcquisitionSources(
        GoalType goalType,
        GoalEntityType entityType,
        string entityId,
        IReadOnlyList<AcquisitionSourceRequest>? sources)
    {
        if (AcquisitionSourceRules.ShapeError(sources) is { } shapeError) return shapeError;

        var character = catalog.Current.CharacterViews.FirstOrDefault(item => item.Id == entityId);
        return AcquisitionSourceRules.SemanticError(
            sources,
            goalType,
            entityType,
            RegularShardBattleIds(character),
            MythicShardBattleIds(character),
            catalog.Current.ShopViews.Select(shop => shop.Id).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>The farming-location override rule, shared by creation (<see cref="Validate"/>) and the details
    /// edit: an Unlock goal's ids must be the character's regular shard nodes; Rank, Ability and Upgrade ids (the
    /// upgrade-node override) must be catalog campaign battles; an Ascension goal takes none (its shard sources
    /// are acquisition sources).</summary>
    public string? ValidateFarmingLocationOverride(GoalType goalType, string entityId, List<string>? farmingLocationIds)
    {
        if (farmingLocationIds is not { Count: > 0 })
            return null;

        switch (goalType)
        {
            case GoalType.Unlock:
                var character = catalog.Current.CharacterViews.FirstOrDefault(item => item.Id == entityId);
                var availableRegular = RegularShardBattleIds(character);
                return farmingLocationIds.Any(id => !availableRegular.Contains(id))
                    ? "An unlock shard location is not available for this character."
                    : null;
            case GoalType.Rank or GoalType.Ability or GoalType.Upgrade:
                var battles = catalog.Current.CampaignBattleViews.Select(battle => battle.Id).ToHashSet(StringComparer.Ordinal);
                return farmingLocationIds.Any(id => !battles.Contains(id))
                    ? "A farming location is not a Game Catalog campaign battle."
                    : null;
            default:
                return $"A {goalType} goal takes no farming locations; use acquisition sources.";
        }
    }

    /// <summary>Every snapshot resource id must name a Game Catalog upgrade material (the snapshot records the
    /// goal's material requirement); counts, lengths and uniqueness are checked by the request validator.</summary>
    public string? ValidateSnapshotResources(CreateGoalSnapshotRequest? snapshot)
    {
        var resources = (snapshot?.InitialRequirement ?? []).Concat(snapshot?.InitialInventoryContribution ?? []).ToList();
        if (resources.Count == 0)
            return null;

        var upgrades = catalog.Current.UpgradeViews.Select(upgrade => upgrade.Id).ToHashSet(StringComparer.Ordinal);
        return resources.Any(resource => !upgrades.Contains(resource.ResourceId.Trim()))
            ? "A snapshot resource is not a Game Catalog upgrade material."
            : null;
    }

    private static HashSet<string> RegularShardBattleIds(GameCatalogCharacterView? character) =>
        character?.ShardLocations.Where(location => !location.IsMythic).Select(location => location.BattleId)
            .ToHashSet(StringComparer.Ordinal) ?? [];

    private static HashSet<string> MythicShardBattleIds(GameCatalogCharacterView? character) =>
        character?.ShardLocations.Where(location => location.IsMythic).Select(location => location.BattleId)
            .ToHashSet(StringComparer.Ordinal) ?? [];

}
