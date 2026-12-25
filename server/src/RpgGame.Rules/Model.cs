namespace RpgGame.Rules;

public readonly record struct GridPosition(int X, int Y)
{
    public static readonly GridPosition Origin = new(0, 0);

    /// <summary>Chebyshev (king-move) distance: diagonal steps cost the same as cardinal ones.</summary>
    public int ChebyshevDistanceTo(GridPosition other) =>
        Math.Max(Math.Abs(X - other.X), Math.Abs(Y - other.Y));

    public override string ToString() => $"({X}, {Y})";
}

/// <summary>A single damage die, e.g. d8. Rolled once per hit (1dN).</summary>
public readonly record struct DamageDie(int Sides)
{
    public static readonly DamageDie D4 = new(4);
    public static readonly DamageDie D6 = new(6);
    public static readonly DamageDie D8 = new(8);

    /// <summary>Parses "d8" or "1d8".</summary>
    public static DamageDie Parse(string text)
    {
        var t = text.Trim().ToLowerInvariant();
        if (t.StartsWith("1d")) t = t[1..];
        if (t.StartsWith('d') && int.TryParse(t[1..], out var sides) && sides > 0)
            return new DamageDie(sides);
        throw new FormatException($"Invalid damage die '{text}'. Expected e.g. \"d8\" or \"1d8\".");
    }

    public override string ToString() => $"1d{Sides}";
}

public enum ActionType
{
    Move,
    MeleeAttack,
    RangedAttack,
    Defend,
    /// <summary>Stops an adjacent Downed combatant bleeding out (3B.5). Resolves in the Effects phase.</summary>
    Stabilize,
    /// <summary>
    /// Uses one of the combatant's abilities (3B.3, <see cref="PlannedAction.AbilityId"/>). Takes one
    /// queue slot; each of its effects resolves in its own phase of that tick.
    /// </summary>
    Ability,
    /// <summary>
    /// A move that doesn't provoke passive opportunity attacks (3B.6, SPRINT_3B6 X4). Shares the movement
    /// budget and path rules of <see cref="Move"/>; prepared movement reactions still see it.
    /// </summary>
    Disengage,
    /// <summary>
    /// Tells every ally what the caller sees (3C.2, SPRINT_3C S2): no target, resolved in the Effects phase from the caller's
    /// sight at the tick's Attack-phase moment (<see cref="TickOutcome.CallOuts"/>). Only allowed in "callout" encounters
    /// (<see cref="PlanValidator"/>); it changes nothing in the fight itself, only what each player is told.
    /// </summary>
    CallOut,
    /// <summary>
    /// Leaves the battle from a map-edge cell (SPRINT_H2_2 E1–E4): no target, the last action of a queue, resolved at the end
    /// of the tick's Effects phase, so an attack in the same tick can still drop the escaper first.
    /// </summary>
    Escape,
}

/// <summary>
/// Where a combatant stands in the fight (3B.5, docs/design/DEFEAT_AND_INCAPACITATION.md).
/// Anyone not <see cref="Standing"/> is out of the fight: they can't act.
/// </summary>
public enum CombatantStatus
{
    Standing,
    /// <summary>At 0 HP and bleeding out: dies when <see cref="CombatantState.BleedoutRoundsLeft"/> runs out.</summary>
    Downed,
    /// <summary>At 0 HP but stabilized: out of this fight, no longer dying.</summary>
    Stable,
    Dead,
    /// <summary>Left the battle over the map's edge (SPRINT_H2_2 E4): not on the map, alive, and not coming back.</summary>
    Escaped,
}

/// <summary>
/// A combatant's derived combat values (roadmap 3B.1). Hand-authored per preset until the stats
/// decision; the rules engine only ever reads these, never where they came from.
/// </summary>
/// <param name="MaxHp">Maximum HP.</param>
/// <param name="MovementRange">Cells the combatant's moves may cover each round, measured along their paths.</param>
/// <param name="Speed">Movement-conflict tiebreaker: the higher Speed takes a contested cell.</param>
/// <param name="MeleeAccuracy">Added to the d20 of this combatant's melee attacks.</param>
/// <param name="RangedAccuracy">Added to the d20 of this combatant's ranged attacks.</param>
/// <param name="Dodge">An attack against this combatant hits when d20 + accuracy is at least this.</param>
/// <param name="BaseDamage">Damage die rolled once per hit.</param>
/// <param name="MaxAp">
/// Action points to spend each round (roadmap 3B.2). Resets every round; costs come from
/// <see cref="RulesConfig.ApCost"/>.
/// </param>
/// <param name="CanBeDowned">
/// At 0 HP this combatant goes Downed (and can be stabilized) instead of dying outright (3B.5).
/// True for party profiles; monsters die at 0 HP unless a preset says otherwise.
/// </param>
public sealed record CombatProfile(
    int MaxHp,
    int MovementRange,
    int Speed,
    int MeleeAccuracy,
    int RangedAccuracy,
    int Dodge,
    DamageDie BaseDamage,
    int MaxAp = CombatProfile.DefaultMaxAp,
    bool CanBeDowned = false)
{
    public const int DefaultMaxAp = 4;

    /// <summary>
    /// The combatant's ability loadout (3B.3): full definitions, copied in when the combatant was
    /// created, so the resolver never needs a catalog.
    /// </summary>
    public IReadOnlyList<AbilityDefinition> Abilities { get; init; } = [];

    /// <summary>
    /// Chance in percent (0–100) to shrug off a harmful condition an enemy puts on this combatant (3B.4,
    /// SPRINT_3B4 C9): a d100 at or under it resists. 0 (the default) rolls nothing.
    /// </summary>
    public int ConditionResist { get; init; }

    /// <summary>
    /// Whether this combatant makes passive opportunity attacks on enemies that step out of its reach
    /// (3B.6, SPRINT_3B6 X5). True by default; false for harmless things such as a training dummy.
    /// </summary>
    public bool OpportunityAttacks { get; init; } = true;

    /// <summary>
    /// How far this combatant sees, in cells (Phase 3C, SPRINT_3C V3): Chebyshev, plus the high-ground bonus, through line
    /// of sight (<see cref="Vision.Sees"/>). Decides only what each player is told, never how a round resolves.
    /// </summary>
    public int VisionRange { get; init; } = RulesConfig.DefaultVisionRange;

    /// <summary>
    /// Bonus to spotting Hidden enemies (3C.3, SPRINT_3C H3, H7): a standing combatant that sees a Hidden enemy that isn't
    /// adjacent spots it at the end of a tick when d20 + this ≥ <see cref="RulesConfig.SpotDifficulty"/>. 0 by default.
    /// </summary>
    public int Perception { get; init; }

    /// <summary>
    /// The combatant's ley affinities (3M.5, SPRINT_3M M17): what Channeling a ley cell does for it. Full definitions, copied
    /// in when the combatant was created. None = ley energy does nothing for it.
    /// </summary>
    public IReadOnlyList<AffinityDefinition> Affinities { get; init; } = [];

    /// <summary>
    /// Always-on trait modifiers (H2.1, SPRINT_H2_1 T3): condition-style modifiers that never end, from class traits such
    /// as Last Stand. Read as derived conditions through <see cref="Traits.Conditions"/>. None by default.
    /// </summary>
    public IReadOnlyList<TraitModifier> AlwaysOn { get; init; } = [];

    // Trait hooks (H2.1, SPRINT_H2_1 T5): typed values with defaults that change nothing, each read in one place. Class traits
    // set them (Field Medic, Ley-Touched, Ambusher); a monster profile or an item could too. The engine never learns trait names.

    /// <summary>
    /// AP costs of basic action types that differ from <see cref="RulesConfig"/>'s for this combatant (T6: Field Medic's
    /// 1-AP Stabilize, Relentless' 1-AP Disengage). Read through <see cref="RulesConfig.ApCost(ActionType, CombatProfile)"/>.
    /// Empty by default; never holds <see cref="ActionType.Ability"/> (abilities carry their own cost).
    /// </summary>
    public IReadOnlyDictionary<ActionType, int> ApCostOverrides { get; init; } = EmptyApCosts;

    /// <summary>
    /// Added to the power of every ley cell this combatant Channels (T7: Ley-Touched +1), at most
    /// <see cref="RulesConfig.MaxLeyPower"/>. Off a ley cell it does nothing. Read in <see cref="Channeling.PowerFor(LeyCell, AbilityDefinition?, CombatProfile)"/>.
    /// </summary>
    public int ChannelingPowerBonus { get; init; }

    /// <summary>Added to <see cref="RulesConfig.AmbushAccuracy"/> when this combatant attacks from hiding (T8: Ambusher +2).</summary>
    public int AmbushAccuracyBonus { get; init; }

    /// <summary>Damage added to an attack this combatant makes from hiding (T8: Ambusher +2), reported as <see cref="AttackOutcome.AmbushDamage"/>.</summary>
    public int AmbushDamageBonus { get; init; }

    /// <summary>Its values in the stamina rules mode (<see cref="RulesConfig.Stamina"/>), or null: it's outside those rules.</summary>
    public StaminaProfile? Stamina { get; init; }

    private static readonly IReadOnlyDictionary<ActionType, int> EmptyApCosts = new Dictionary<ActionType, int>();

    /// <summary>The loadout's ability with this id, or null.</summary>
    public AbilityDefinition? FindAbility(string? id) =>
        id is null ? null : Abilities.FirstOrDefault(a => a.Id == id);

    // Records compare collections by reference; the loadout is compared by content.
    public bool Equals(CombatProfile? other) =>
        other is not null
        && MaxHp == other.MaxHp && MovementRange == other.MovementRange && Speed == other.Speed
        && MeleeAccuracy == other.MeleeAccuracy && RangedAccuracy == other.RangedAccuracy
        && Dodge == other.Dodge && BaseDamage == other.BaseDamage && MaxAp == other.MaxAp
        && CanBeDowned == other.CanBeDowned && ConditionResist == other.ConditionResist
        && OpportunityAttacks == other.OpportunityAttacks && VisionRange == other.VisionRange && Perception == other.Perception
        && Abilities.SequenceEqual(other.Abilities) && Affinities.SequenceEqual(other.Affinities)
        && AlwaysOn.SequenceEqual(other.AlwaysOn)
        && ApCostOverrides.Count == other.ApCostOverrides.Count
        && ApCostOverrides.All(kv => other.ApCostOverrides.TryGetValue(kv.Key, out var c) && c == kv.Value)
        && ChannelingPowerBonus == other.ChannelingPowerBonus
        && AmbushAccuracyBonus == other.AmbushAccuracyBonus && AmbushDamageBonus == other.AmbushDamageBonus
        && Stamina == other.Stamina;

    public override int GetHashCode() =>
        HashCode.Combine(MaxHp, MovementRange, Speed, MeleeAccuracy, RangedAccuracy, Dodge, BaseDamage, HashCode.Combine(MaxAp, CanBeDowned, Abilities.Count));

    /// <summary>The placeholder values: 20 HP, 6 cells, Speed 10, +0 accuracy, Dodge 10, d8, 4 AP.</summary>
    public static CombatProfile Default { get; } = new(20, 6, 10, 0, 0, 10, DamageDie.D8);
}

/// <param name="Position">
/// Current cell, or null if the combatant has no map position. Such a combatant isn't on the map:
/// it can't move, can't make or receive melee attacks, and doesn't block anyone.
/// </param>
/// <param name="Status">Standing, Downed, Stable, Dead (3B.5) or Escaped (SPRINT_H2_2 E4).</param>
/// <param name="BleedoutRoundsLeft">While Downed: end-of-round countdowns left before dying. 0 otherwise.</param>
public sealed record CombatantState(
    string Id,
    string Name,
    int Hp,
    CombatProfile Profile,
    GridPosition? Position,
    CombatantStatus Status = CombatantStatus.Standing,
    int BleedoutRoundsLeft = 0)
{
    public int MaxHp => Profile.MaxHp;
    public int Speed => Profile.Speed;

    /// <summary>
    /// Team name (3B.3). Who is an ally or an enemy is decided only by <see cref="Relations.Between"/>.
    /// Empty: an enemy of everyone. A free string, so any number of teams works.
    /// </summary>
    public string Team { get; init; } = "";

    /// <summary>Abilities on cooldown: ability id → rounds left before it can be planned again (3B.3).</summary>
    public IReadOnlyDictionary<string, int> Cooldowns { get; init; } = EmptyCooldowns;

    /// <summary>Rounds before <paramref name="abilityId"/> can be planned again; 0 = ready.</summary>
    public int CooldownLeft(string abilityId) => Cooldowns.GetValueOrDefault(abilityId);

    private static readonly IReadOnlyDictionary<string, int> EmptyCooldowns = new Dictionary<string, int>();

    /// <summary>
    /// Conditions on this combatant (3B.4), in the order they were applied. What they do is worked out by
    /// <see cref="ConditionMath"/>. Falling (Downed or Dead) clears them.
    /// </summary>
    public IReadOnlyList<ActiveCondition> Conditions { get; init; } = [];

    /// <summary>
    /// Hidden from its enemies (3C.3, SPRINT_3C H1): they don't see it even inside their vision, can't target it, and it
    /// provokes no reactions from them, until it's spotted (<see cref="TickOutcome.Spotted"/>) or reveals itself by attacking
    /// (<see cref="TickOutcome.Revealed"/>). Its own side sees it. A state, not a condition: it's secret and ends on events.
    /// Falling clears it (a body is in plain sight).
    /// </summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// Stamina now, in the stamina rules mode (<see cref="RulesConfig.Stamina"/>); null = full. Can be below 0 (debt).
    /// </summary>
    public int? Stamina { get; init; }

    /// <summary>Rounds, this one included, during which it can't be Staggered again (SPRINT_STAMINA_PROTOTYPE T5).</summary>
    public int SteadyRounds { get; init; }

    /// <summary>Whether this condition is on the combatant.</summary>
    public bool HasCondition(string conditionId) => Conditions.Any(c => c.Id == conditionId);

    // Records compare collections by reference; cooldowns and conditions are compared by content so two states
    // with the same values are equal (determinism tests, scenario checks).
    public bool Equals(CombatantState? other) =>
        other is not null
        && Id == other.Id && Name == other.Name && Hp == other.Hp
        && Equals(Profile, other.Profile) && Position == other.Position
        && Status == other.Status && BleedoutRoundsLeft == other.BleedoutRoundsLeft
        && Team == other.Team && Hidden == other.Hidden
        && Stamina == other.Stamina && SteadyRounds == other.SteadyRounds
        && Cooldowns.Count == other.Cooldowns.Count
        && Cooldowns.All(kv => other.Cooldowns.TryGetValue(kv.Key, out var v) && v == kv.Value)
        && Conditions.SequenceEqual(other.Conditions);

    public override int GetHashCode() => HashCode.Combine(Id, Hp, Position, Status, BleedoutRoundsLeft, Team, Cooldowns.Count, Conditions.Count);

    /// <summary>Out of the fight: Downed, Stable, Dead or Escaped. Such a combatant can't act or be fought.</summary>
    public bool IsDefeated => Status != CombatantStatus.Standing;
}

/// <param name="Map">The battlefield (SPRINT_3M M6): size and terrain. Paths and the movement budget follow it.</param>
public sealed record EncounterState(
    BattleMap Map,
    IReadOnlyList<CombatantState> Combatants)
{
    /// <summary>A state on a blank map (no walls) of this size.</summary>
    public EncounterState(int gridWidth, int gridHeight, IReadOnlyList<CombatantState> combatants)
        : this(BattleMap.Open(gridWidth, gridHeight), combatants)
    {
    }

    public int GridWidth => Map.Width;
    public int GridHeight => Map.Height;
}

/// <param name="TargetCell">Set for <see cref="ActionType.Move"/>, <see cref="ActionType.Disengage"/> and abilities that move to a cell.</param>
/// <param name="TargetCombatantId">Set for attacks, Stabilize and single-target abilities.</param>
/// <param name="AbilityId">Set for <see cref="ActionType.Ability"/>: which loadout ability.</param>
/// <param name="TargetCombatantIds">Abilities that pick several targets (3B.3 PR 2).</param>
public sealed record PlannedAction(
    ActionType Type,
    GridPosition? TargetCell = null,
    string? TargetCombatantId = null,
    string? AbilityId = null,
    IReadOnlyList<string>? TargetCombatantIds = null)
{
    public static PlannedAction Move(int x, int y) => new(ActionType.Move, new GridPosition(x, y));
    public static PlannedAction Melee(string targetId) => new(ActionType.MeleeAttack, TargetCombatantId: targetId);
    public static PlannedAction Ranged(string targetId) => new(ActionType.RangedAttack, TargetCombatantId: targetId);
    public static PlannedAction Defend() => new(ActionType.Defend);
    public static PlannedAction Disengage(int x, int y) => new(ActionType.Disengage, new GridPosition(x, y));
    public static PlannedAction CallOut() => new(ActionType.CallOut);
    public static PlannedAction Escape() => new(ActionType.Escape);
    public static PlannedAction Stabilize(string targetId) => new(ActionType.Stabilize, TargetCombatantId: targetId);
    public static PlannedAction Ability(string abilityId, string? targetId = null) =>
        new(ActionType.Ability, TargetCombatantId: targetId, AbilityId: abilityId);
    /// <summary>An ability aimed at a cell (a move to a cell, e.g. Dash).</summary>
    public static PlannedAction AbilityAt(string abilityId, int x, int y) =>
        new(ActionType.Ability, new GridPosition(x, y), AbilityId: abilityId);
}
