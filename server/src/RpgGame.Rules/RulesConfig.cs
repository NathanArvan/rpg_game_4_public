namespace RpgGame.Rules;

/// <summary>
/// Tunable rule constants shared by every combatant. Per-combatant values (accuracy, dodge,
/// movement range, AP budget, …) live on <see cref="CombatProfile"/>.
/// </summary>
public sealed record RulesConfig
{
    // Declared before Default: static initializers run in order, and Default reads it.
    /// <summary>The built-in Guarded condition (+3 Dodge).</summary>
    public static ConditionDefinition DefaultGuarded { get; } =
        new(GuardedId, "Guarded", Harmful: false, Tags: [], new Modifiers(Dodge: 3));

    public static RulesConfig Default { get; } = new();

    /// <summary>
    /// The stamina rules mode (docs/roadmap/SPRINT_STAMINA_PROTOTYPE.md T1), or null (the default): off, and nothing changes.
    /// </summary>
    public StaminaRules? Stamina { get; init; }

    /// <summary>Largest map side, in cells (SPRINT_3M M1): maps are at most 60×60.</summary>
    public const int MaxGridSize = 60;

    /// <summary>Smallest map side, in cells (SPRINT_3M M1).</summary>
    public const int MinGridSize = 5;

    /// <summary>Vision range of a profile that doesn't set one (SPRINT_3C V3).</summary>
    public const int DefaultVisionRange = 8;

    /// <summary>Largest vision range a profile may have (SPRINT_3C V3).</summary>
    public const int MaxVisionRange = 20;

    /// <summary>
    /// What d20 + Perception must reach to spot a Hidden enemy that isn't adjacent (3C.3, SPRINT_3C H3). An adjacent one is
    /// spotted automatically.
    /// </summary>
    public const int SpotDifficulty = 15;

    /// <summary>Accuracy for an attack made while Hidden from its target (3C.3, SPRINT_3C H6): the ambush bonus.</summary>
    public const int AmbushAccuracy = 2;

    /// <summary>How far a Downed or Stable combatant sees (SPRINT_3C V1): adjacent cells only.</summary>
    public const int DownedVisionRange = 1;

    /// <summary>
    /// The twelve ley aspects (SPRINT_3M M15 (a), LEY_LINES.md §7.1), sent to the client on the map. A catalog file from
    /// 3D.4, when aspects gain effects of their own.
    /// </summary>
    public static IReadOnlyList<string> Aspects { get; } =
        ["flame", "stone", "water", "metal", "wood", "wind", "holy", "unholy", "death", "life", "order", "chaos"];

    /// <summary>Opposed aspect pairs (LEY_LINES.md §7.1): they decide overlaps (the stronger wins, the other isn't there).</summary>
    public static IReadOnlyList<(string A, string B)> OpposedAspects { get; } =
        [("life", "death"), ("holy", "unholy"), ("order", "chaos"), ("flame", "water"), ("wood", "metal"), ("stone", "wind")];

    /// <summary>The aspect opposed to <paramref name="aspect"/>, or null.</summary>
    public static string? OppositeAspect(string aspect)
    {
        foreach (var (a, b) in OpposedAspects)
        {
            if (a == aspect) return b;
            if (b == aspect) return a;
        }
        return null;
    }

    /// <summary>Most rounds Channeling can take off a cooldown, whatever its source (SPRINT_3M M17).</summary>
    public const int MaxLeyCooldownReduction = 2;

    /// <summary>Highest ley power an action can count (an aspect's power + 1 for a matching ability, L10).</summary>
    public const int MaxLeyPower = 4;

    /// <summary>Highest power a map's ley point may have.</summary>
    public const int MaxLeyPointPower = 3;

    /// <summary>
    /// The terrain types a map may use (SPRINT_3M M20), with their movement costs and blocks-movement / blocks-sight
    /// flags: a fixed list in code, sent to the client on the map. The same list as <see cref="TerrainType.All"/>.
    /// </summary>
    public static IReadOnlyList<TerrainType> Terrain => TerrainType.All;

    /// <summary>
    /// Extra movement points to step onto a body (Downed, Stable or Dead, any side) on top of its terrain (SPRINT_3M B1,
    /// M20). Nobody ends a move on one. The client's pathfinder mirrors it, pinned by contracts/pathfinding-cases.json.
    /// </summary>
    public const int BodyMoveCost = 1;

    /// <summary>
    /// Extra movement points to step up a slope, one level (SPRINT_3M M21 #3, ELEVATION.md §4). Going down costs nothing
    /// extra; two or more levels is a cliff, impassable both ways. Mirrored by the client, pinned by
    /// contracts/pathfinding-cases.json.
    /// </summary>
    public const int SlopeUpCost = 1;

    /// <summary>Melee needs the two cells at most this many levels apart, as well as reach (M21 #7): not across a cliff.</summary>
    public const int MaxMeleeHeightDifference = 1;

    /// <summary>Accuracy for attacking from higher ground, melee or ranged; no penalty uphill (M21 #6).</summary>
    public const int HighGroundAccuracy = 2;

    /// <summary>The most range standing higher adds: +1 per level above the target (M21 #8).</summary>
    public const int MaxHeightRangeBonus = 3;

    /// <summary>Max Chebyshev distance for a melee attack, checked after movement.</summary>
    public int MeleeReach { get; init; } = 1;

    /// <summary>AP cost of one Move (roadmap 3B.2). All of a round's moves share the mover's MovementRange cells.</summary>
    public int MoveApCost { get; init; } = 1;

    /// <summary>
    /// AP cost of one Disengage (3B.6, SPRINT_3B6 X4): a move that doesn't provoke opportunity attacks. More
    /// than a Move, so stepping away safely costs something.
    /// </summary>
    public int DisengageApCost { get; init; } = 2;

    /// <summary>AP cost of one melee attack.</summary>
    public int MeleeApCost { get; init; } = 2;

    /// <summary>AP cost of one ranged attack.</summary>
    public int RangedApCost { get; init; } = 2;

    /// <summary>AP cost of one Defend.</summary>
    public int DefendApCost { get; init; } = 1;

    /// <summary>AP cost of one Stabilize (3B.5): the same as an attack, so rescuing competes with attacking.</summary>
    public int StabilizeApCost { get; init; } = 2;

    /// <summary>AP cost of one Call Out (3C.2, SPRINT_3C S2): sharing what you see costs time.</summary>
    public int CallOutApCost { get; init; } = 1;

    /// <summary>AP cost of one Escape (SPRINT_H2_2 E1).</summary>
    public int EscapeApCost { get; init; } = 1;

    /// <summary>
    /// Rounds a last known position (stale intel) stays on a player's map after the round it was gathered in (3C.2,
    /// SPRINT_3C S4): gathered in round r, it's shown in the planning phases of rounds r+1 to r+3.
    /// </summary>
    public const int IntelExpiryRounds = 3;

    /// <summary>
    /// Rounds a Downed combatant has before dying: allies get this many planning phases to stabilize
    /// them (the round they fell in doesn't count). Flat for now; to come from a stat such as
    /// Hardiness once character stats exist (DEFEAT_AND_INCAPACITATION.md).
    /// </summary>
    public int BleedoutRounds { get; init; } = 2;

    /// <summary>
    /// The condition Defend grants (3B.4, SPRINT_3B4 C7): +3 Dodge from the start of the Defend's tick until
    /// the end of the round. Built in, so Rules (and scenarios) need no catalog for it.
    /// </summary>
    public ConditionDefinition GuardedCondition { get; init; } = DefaultGuarded;

    /// <summary>Id of <see cref="GuardedCondition"/>.</summary>
    public const string GuardedId = "guarded";

    public int ApCost(ActionType type) => type switch
    {
        ActionType.Move => MoveApCost,
        ActionType.MeleeAttack => MeleeApCost,
        ActionType.RangedAttack => RangedApCost,
        ActionType.Defend => DefendApCost,
        ActionType.Stabilize => StabilizeApCost,
        ActionType.Disengage => DisengageApCost,
        ActionType.CallOut => CallOutApCost,
        ActionType.Escape => EscapeApCost,
        ActionType.Ability => throw new ArgumentException("An ability's cost comes from its definition: use ApCost(action, profile).", nameof(type)),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown action type."),
    };

    /// <summary>
    /// AP cost of one queued action: basic actions from this config, abilities from their definition
    /// in <paramref name="profile"/>'s loadout (3B.3). An ability the profile doesn't have costs 0:
    /// <see cref="PlanValidator"/> rejects it and the resolver wastes it, so it never buys anything.
    /// </summary>
    public int ApCost(PlannedAction action, CombatProfile profile) => action.Type == ActionType.Ability
        ? profile.FindAbility(action.AbilityId)?.ApCost ?? 0
        : ApCost(action.Type, profile);

    /// <summary>
    /// AP cost of a basic action type for <paramref name="profile"/>: its <see cref="CombatProfile.ApCostOverrides"/> entry
    /// (a trait hook, SPRINT_H2_1 T6: Field Medic's 1-AP Stabilize), else this config's cost.
    /// </summary>
    public int ApCost(ActionType type, CombatProfile profile) =>
        profile.ApCostOverrides.TryGetValue(type, out var cost) ? cost : ApCost(type);

    /// <summary>Basic action types (everything except <see cref="ActionType.Ability"/>), whose cost is fixed.</summary>
    public static IEnumerable<ActionType> BasicActionTypes =>
        Enum.GetValues<ActionType>().Where(t => t != ActionType.Ability);
}
