namespace TacticusPlanner.Domain.Goals;

/// <summary>
/// The goal's target, grouped by goal kind so a whole group is null-or-fully-present rather than every
/// field independently nullable (mirrors V1's <c>IPersonalGoal</c> shape at the group level) — only the
/// group relevant to the owning <see cref="Goal.EntityType"/>/<see cref="Goal.GoalType"/> pair is
/// populated. The start/baseline is immutable after creation; only the <em>end</em> target can change, and
/// only through the target section of <c>PUT /goals/{id}</c> (revision-checked) — see <c>goal-target-editing</c>.
/// </summary>
public sealed class GoalConfig
{
    public RankTarget? Rank { get; set; }

    /// <summary>A single progression selector value (see plan §5), not separate rarity/star pairs.</summary>
    public ProgressionTarget? Progression { get; set; }

    public AbilityTarget? Ability { get; set; }

    public UpgradeTarget? Upgrade { get; set; }

    public FarmingStrategy FarmingStrategy { get; set; } = FarmingStrategy.TotalUpgrades;

    /// <summary>The player levels this goal's character without XP books ("Manually farm XP"), so the goal claims none
    /// and gets no XP date. Only on Character Rank and Ability goals; false on a goal saved before this field
    /// existed.</summary>
    public bool ManualXp { get; set; }

    /// <summary>The shard acquisition sources chosen for an Unlock/Ascension goal (plan: multi-select
    /// Campaigns/Onslaught/Shops picker) — an ordered, open set so a later run-based source
    /// (<c>Incursion</c>, tacticus-planner-apps#106) is an allow-list addition, not a schema break. Null
    /// means "unrestricted campaign farming", the pre-picker default. Character Rank, Upgrade, and
    /// Machine-of-War Ability goals may instead carry only <c>Shop</c> entries naming
    /// <see cref="MythicMaterialIds"/> offers; for them null means "every available offer" (resolved
    /// client-side) and an empty <c>Shop</c> entry means "none".</summary>
    public List<AcquisitionSource>? AcquisitionSources { get; set; }

    /// <summary>Per-goal farming location override (plan §6) for the Rank/Ability <em>upgrade</em>-node
    /// farm, as raw <see cref="CampaignBattleId"/> values — stored unwrapped since it's a scalar list
    /// nested in the <c>config</c> jsonb column (Vogen's cross-assembly EFCore discovery gap means
    /// custom-struct primitive collections aren't recognized there; the strong id is enforced at the API
    /// request boundary instead, see <c>CreateGoalConfigRequest</c>/<c>UpdateGoalRequest</c>). Null/empty
    /// means the lowest-energy valid location is chosen dynamically; the snapshot freezes requirements
    /// only, never the chosen location (plan §10). The Unlock/Ascension <em>shard</em>-node role moved to
    /// <see cref="AcquisitionSources"/>.</summary>
    public List<string>? FarmingLocationIds { get; set; }
}

public sealed class RankTarget
{
    public required int Start { get; set; }
    public bool StartPointFive { get; set; }
    public int StartAppliedUpgrades { get; set; }
    public required int End { get; set; }
    public bool EndPointFive { get; set; }
    public int EndAppliedUpgrades { get; set; }
}

public sealed class ProgressionTarget
{
    public required string Start { get; set; }
    public required string End { get; set; }
}

public sealed class AbilityTarget
{
    public int ActiveStart { get; set; }
    public int ActiveEnd { get; set; }
    public int PassiveStart { get; set; }
    public int PassiveEnd { get; set; }
}

/// <summary>One or more specific upgrade materials, each with its own target quantity — the owning
/// unit's own Rank (Character) or Ability (Mow) requirements bound which upgrade ids are relevant
/// (enforced server-side, see <c>GoalTargetValidationService</c>).</summary>
public sealed class UpgradeTarget
{
    public List<UpgradeMaterialTarget> Targets { get; set; } = [];

    /// <summary>Character only: the rank range the goal was created against (client overlap de-duplication).</summary>
    public UpgradeRange? RankRange { get; set; }

    /// <summary>Mow only: the active-ability level range, independent of <see cref="PassiveRange"/>.</summary>
    public UpgradeRange? ActiveRange { get; set; }

    /// <summary>Mow only: the passive-ability level range, independent of <see cref="ActiveRange"/>.</summary>
    public UpgradeRange? PassiveRange { get; set; }
}

public sealed class UpgradeRange
{
    public required int Start { get; set; }
    public required int End { get; set; }
}

public sealed class UpgradeMaterialTarget
{
    public required string UpgradeId { get; set; }
    public required int Quantity { get; set; }
}

public enum FarmingStrategy
{
    TotalUpgrades,
    EveryStep,
    Milestones,
    MajorMilestones,
}
