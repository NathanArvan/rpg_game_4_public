namespace RpgGame.Rules;

/// <param name="Next">Encounter state after the round: final positions, HP and defeated flags.</param>
/// <param name="DefeatedThisRound">Combatants who stopped standing this round (went Downed or died), in the order detected.</param>
/// <param name="ResolvedPlans">The queues the round actually resolved, in plan order: each one cut to what its
/// combatant could afford. Queue position i resolved in tick i (unless the combatant was defeated first).</param>
public sealed record RoundOutcome(
    EncounterState Next,
    IReadOnlyList<TickOutcome> Ticks,
    IReadOnlyList<string> DefeatedThisRound,
    IReadOnlyDictionary<string, IReadOnlyList<PlannedAction>> ResolvedPlans,
    IReadOnlyList<BleedoutOutcome> EndOfRound)
{
    /// <summary>Conditions that ran out at the end of this round (3B.4), in combatant order.</summary>
    public IReadOnlyList<ExpiredCondition> ExpiredConditions { get; init; } = [];

    /// <summary>
    /// Periodic damage and healing at the end of this round (3B.4 PR 2, SPRINT_3B4 C11), before bleedout:
    /// combatant order, then the order the conditions were applied. Netted per combatant as one batch.
    /// </summary>
    public IReadOnlyList<PeriodicOutcome> PeriodicEffects { get; init; } = [];

    /// <summary>
    /// Combatants who were out of the fight (Downed or Stable) when the round started and are
    /// standing again at its end, because a heal brought them back (3B.3, ABILITIES.md A8).
    /// Someone who went down and was healed back up within the round is in neither this list nor
    /// <see cref="DefeatedThisRound"/>.
    /// </summary>
    public IReadOnlyList<string> RevivedThisRound { get; init; } = [];

    /// <summary>Stamina got back at the end of the round, in combatant order (stamina rules mode only).</summary>
    public IReadOnlyList<StaminaRecovered> StaminaRecovered { get; init; } = [];

    /// <summary>
    /// Prepared reactions still watching when the round ended (3B.6, SPRINT_3B6 X10), in combatant order: they never
    /// fired. No AP is refunded and the cooldown has already started.
    /// </summary>
    public IReadOnlyList<PreparedReaction> UnusedReactions { get; init; } = [];
}

/// <summary>A combatant's prepared reaction (3B.6): who is watching, with which ability.</summary>
public sealed record PreparedReaction(string CombatantId, string AbilityId)
{
    /// <summary>Rounds Channeling took off its cooldown, which starts when it starts watching (SPRINT_3M M17).</summary>
    public int CooldownReduction { get; init; }
}

/// <summary>
/// End of round for one combatant who was already Downed when the round started (3B.5): its
/// bleedout countdown went down by one, and it died if that reached 0.
/// </summary>
public sealed record BleedoutOutcome(string CombatantId, int RoundsLeft, bool Died);

public sealed record TickOutcome(
    int Index,
    IReadOnlyList<MovementOutcome> Movements,
    IReadOnlyList<AttackOutcome> Attacks,
    IReadOnlyList<EffectOutcome> Effects)
{
    /// <summary>Abilities used this tick (3B.3), one entry per activation, in plan order.</summary>
    public IReadOnlyList<AbilityUse> AbilityUses { get; init; } = [];

    /// <summary>Heals this tick (3B.3), resolved with the attacks, in plan order then target order.</summary>
    public IReadOnlyList<HealOutcome> Heals { get; init; } = [];

    /// <summary>
    /// Conditions applied this tick (3B.4): Defend's Guarded at the start of the tick, then ability
    /// conditions in the Effects phase, in plan order then target order.
    /// </summary>
    public IReadOnlyList<ConditionOutcome> Conditions { get; init; } = [];

    /// <summary>
    /// Actions that didn't resolve this tick because a condition stopped them (3B.4 PR 3, SPRINT_3B4 C8): a
    /// Stunned combatant's queued action, or a Rooted combatant's plain move. In plan order.
    /// </summary>
    public IReadOnlyList<BlockedAction> Blocked { get; init; } = [];

    /// <summary>
    /// Reactions this tick (3B.6, SPRINT_3B6 X3), in resolution order: by movement step, then mover plan order,
    /// then reactor (combatant) order. Each resolved on the spot, at the step that provoked it.
    /// </summary>
    public IReadOnlyList<ReactionOutcome> Reactions { get; init; } = [];

    /// <summary>
    /// Prepared reactions that started watching at the start of this tick (3B.6, SPRINT_3B6 X8), in plan order. The
    /// ability is used (its cooldown starts) whether or not it ever fires.
    /// </summary>
    public IReadOnlyList<PreparedReaction> Watching { get; init; } = [];

    /// <summary>Call Outs this tick (3C.2, SPRINT_3C S2), resolved in the Effects phase, in plan order.</summary>
    public IReadOnlyList<CallOutOutcome> CallOuts { get; init; } = [];

    /// <summary>Hide attempts this tick (3C.3, SPRINT_3C H2), resolved in the Effects phase, in plan order.</summary>
    public IReadOnlyList<HideOutcome> Hides { get; init; } = [];

    /// <summary>
    /// Hidden combatants that revealed themselves this tick (3C.3, SPRINT_3C H4): an attack, an enemy-targeting condition
    /// or a prepared reaction made from hiding. In the order it happened.
    /// </summary>
    public IReadOnlyList<RevealOutcome> Revealed { get; init; } = [];

    /// <summary>
    /// Spot checks at the end of this tick (3C.3, SPRINT_3C H3): hidden combatants in combatant order, spotters in combatant
    /// order; failed rolls are listed too (<see cref="SpotOutcome.Success"/>). At most one success per hidden combatant.
    /// </summary>
    public IReadOnlyList<SpotOutcome> SpotChecks { get; init; } = [];

    /// <summary>Escapes tried this tick (SPRINT_H2_2 E4), after its other effects, in plan order.</summary>
    public IReadOnlyList<EscapeOutcome> Escapes { get; init; } = [];

    /// <summary>Whose stamina changed this tick, in combatant order (stamina rules mode only).</summary>
    public IReadOnlyList<StaminaChange> Stamina { get; init; } = [];

    /// <summary>The successful spot checks of this tick: who was spotted, and by whom.</summary>
    public IEnumerable<SpotOutcome> Spotted => SpotChecks.Where(s => s.Success);
}

/// <summary>An Escape (SPRINT_H2_2 E4): the combatant left the battle, unless it was wasted (it fell first, or wasn't on the edge).</summary>
public sealed record EscapeOutcome(string CombatantId, WastedReason WastedReason = WastedReason.None)
{
    public bool Success => WastedReason == WastedReason.None;
}

/// <summary>A Hide attempt (3C.3, SPRINT_3C H2): it worked unless <see cref="SeenById"/> names an enemy that saw the hider.</summary>
public sealed record HideOutcome(string CombatantId, string AbilityId, string? SeenById)
{
    public bool Success => SeenById is null;
}

/// <summary>
/// A Hidden combatant revealing itself (3C.3, SPRINT_3C H4).
/// </summary>
/// <param name="Step">The movement step of the reaction that revealed it (from 1), or 0 for the tick's Attack or Effects
/// phase (an attack, a condition, an attack trigger such as Intercept).</param>
public sealed record RevealOutcome(string CombatantId, int Step);

/// <summary>
/// One spot check (3C.3, SPRINT_3C H3) at the end of a tick: <see cref="SpotterId"/> saw where <see cref="HiddenId"/> stood.
/// An adjacent spotter spots it automatically (no dice); otherwise d20 + Perception ≥ <see cref="RulesConfig.SpotDifficulty"/>.
/// </summary>
/// <param name="D20">The die, or null for an automatic spot.</param>
public sealed record SpotOutcome(string HiddenId, string SpotterId, bool Automatic, bool Success, int? D20 = null, int Perception = 0)
{
    /// <summary>d20 + Perception, or null for an automatic spot.</summary>
    public int? Total => D20 + Perception;
}

/// <summary>
/// A Call Out (3C.2, SPRINT_3C S2): the enemies <see cref="CallerId"/> saw at the tick's Attack-phase moment (after its
/// movement), reported to every ally. Dead enemies aren't reported.
/// </summary>
/// <param name="Reported">The enemies it saw, in combatant order, with where they stood and their status then.</param>
public sealed record CallOutOutcome(string CallerId, IReadOnlyList<ReportedEnemy> Reported);

/// <summary>One enemy a Call Out reported: where it stood and how it was doing when the caller saw it.</summary>
public sealed record ReportedEnemy(string CombatantId, GridPosition Position, CombatantStatus Status);

/// <summary>What kind of reaction fired (3B.6).</summary>
public enum ReactionKind
{
    /// <summary>A passive opportunity attack: an enemy stepped out of the reactor's reach.</summary>
    Opportunity,
    /// <summary>A prepared reaction: an ability with <see cref="AbilityActivation.Prepared"/> whose trigger was met.</summary>
    Prepared,
}

/// <summary>
/// One reaction (3B.6, SPRINT_3B6 X1–X3): <paramref name="ReactorId"/> reacted to <paramref name="TriggerId"/>.
/// </summary>
/// <param name="AbilityId">The prepared ability that fired, or null for an opportunity attack.</param>
/// <param name="Step">The movement step it fired on, from 1 (the mover's step 1 is its first cell after the start).</param>
/// <param name="Attack">The attack it made. Its HP before / after are the target's HP around that step's batch.</param>
/// <remarks>Attack triggers (3B.6 PR 3) fire before the Attack phase rolls: <paramref name="Step"/> is 0 and
/// <paramref name="Attack"/> null; <paramref name="TriggerId"/> is the attacker (for Parry, the first one in plan order).</remarks>
public sealed record ReactionOutcome(
    string ReactorId,
    string TriggerId,
    ReactionKind Kind,
    string? AbilityId,
    int Step,
    AttackOutcome? Attack)
{
    /// <summary>Intercept: the ally the attack was meant for (the attack is in the tick's attacks, made on the reactor).</summary>
    public string? InterceptedFromId { get; init; }

    /// <summary>Parry: the Dodge it added against every matching attack on the reactor this tick.</summary>
    public int ReactionDodge { get; init; }
}

/// <summary>Why a mover stopped short of the end of its path (3B.6, SPRINT_3B6 X14).</summary>
public enum StopReason
{
    /// <summary>It didn't stop short (or only ran out of budget or grid).</summary>
    None,
    /// <summary>Someone was in the way (<see cref="MovementOutcome.BlockedById"/>).</summary>
    Blocked,
    /// <summary>A reaction dropped it mid-path: it stays on the cell it fell on.</summary>
    Fell,
}

/// <summary>
/// A queued action a condition stopped (3B.4 PR 3): <paramref name="ConditionId"/> blocks every action
/// (<see cref="BlockKind.All"/>, Stunned) or moves (<see cref="BlockKind.Move"/>, Rooted). A blocked ability
/// isn't used, so its cooldown doesn't start.
/// </summary>
public sealed record BlockedAction(string CombatantId, PlannedAction Action, string ConditionId, BlockKind Block = BlockKind.All);

/// <summary>
/// One periodic effect at the end of a round (3B.4 PR 2): a condition's damage or healing on its bearer.
/// All of a combatant's periodic effects are netted together, so <see cref="HpBefore"/>, <see cref="HpAfter"/>
/// and <see cref="Status"/> are the same on each of that combatant's entries.
/// </summary>
/// <param name="Amount">HP rolled: damage after the bearer's damage-taken modifiers, or healing (≥ 0).</param>
/// <param name="ConditionDamage">How much the bearer's damage-taken modifiers changed the damage, signed (0 for heals).</param>
/// <param name="HpBefore">The bearer's HP before the end of round.</param>
/// <param name="HpAfter">The bearer's HP after all its periodic effects were netted (capped at MaxHp, never below 0).</param>
/// <param name="Status">The bearer's status afterwards: Downed or Dead if this made it fall.</param>
/// <param name="Fell">The bearer fell to these effects.</param>
public sealed record PeriodicOutcome(
    string CombatantId,
    string ConditionId,
    PeriodicKind Kind,
    int Amount,
    int HpBefore,
    int HpAfter,
    CombatantStatus Status,
    bool Fell = false,
    int ConditionDamage = 0)
{
    /// <summary>
    /// Who put the condition on the bearer, or null when nobody did (Channeling). Battle reports credit the damage or healing
    /// to them (SPRINT_H2_2B M4); it isn't sent to clients.
    /// </summary>
    public string? SourceId { get; init; }
}

/// <summary>A condition that ran out at the end of a round (3B.4).</summary>
public sealed record ExpiredCondition(string CombatantId, string ConditionId);

public enum ConditionResultKind
{
    /// <summary>The target didn't have it; now it does.</summary>
    Applied,
    /// <summary>The target already had it: it now lasts the longer of the two durations (SPRINT_3B4 C12).</summary>
    Refreshed,
    /// <summary>The target resisted it (ConditionResist, 3B.4 PR 2).</summary>
    Resisted,
    /// <summary>Nothing happened: see <see cref="ConditionOutcome.WastedReason"/>.</summary>
    Wasted,
}

/// <summary>One attempt to put a condition on one target (3B.4).</summary>
/// <param name="SourceId">Who applied it (the defender, for Guarded).</param>
/// <param name="AbilityId">The ability that applied it, or null for Defend's Guarded.</param>
/// <param name="RoundsLeft">Its rounds left afterwards (C5); 0 for a wasted or resisted one.</param>
/// <param name="WastedReason">Why nothing happened, for <see cref="ConditionResultKind.Wasted"/>:
/// out of range, wrong side, target down, or <see cref="WastedReason.Missed"/> (it needed a hit).</param>
public sealed record ConditionOutcome(
    string SourceId,
    string TargetId,
    string ConditionId,
    string? AbilityId,
    ConditionResultKind Result,
    int RoundsLeft,
    WastedReason WastedReason = WastedReason.None)
{
    public bool Wasted => Result == ConditionResultKind.Wasted;
}

/// <summary>
/// One ability activation (3B.3): who used what, on whom. Its effects' results are in the tick's
/// other lists, tagged with the same ability id. <see cref="WastedReason"/> is set when the
/// activation itself failed: refused (not in the loadout, on cooldown) or, for an
/// <see cref="TargetKind.Auto"/> ability, nobody to hit (<see cref="WastedReason.NoTargets"/>, which
/// still starts the cooldown). A chosen target that turned out out of range or already defeated is
/// reported on that target's attack or heal instead.
/// </summary>
/// <param name="TargetIds">The chosen targets; for an <see cref="TargetKind.Auto"/> ability, the ones found when it resolved.</param>
/// <param name="StartedCooldown">The use put the ability on cooldown (every use that wasn't refused).</param>
public sealed record AbilityUse(
    string CombatantId,
    string AbilityId,
    IReadOnlyList<string> TargetIds,
    WastedReason WastedReason = WastedReason.None,
    bool StartedCooldown = false)
{
    public bool Wasted => WastedReason != WastedReason.None;

    /// <summary>Rounds Channeling took off its cooldown (SPRINT_3M M17); the end of round sets it to the cooldown minus this, at least 1.</summary>
    public int CooldownReduction { get; init; }

    /// <summary>Stamina it gave its user back (Hold Fast, stamina rules), 0 at full stamina; null for an ability that gives none.</summary>
    public int? StaminaRestored { get; init; }
}

/// <param name="Path">Cells actually traversed, starting with the origin cell. A single cell means the combatant stayed put.</param>
/// <param name="BlockedById">Who stopped this mover.</param>
/// <param name="AbilityId">The ability that made this move (Dash, Charge), or null for a plain move (3B.3).</param>
/// <param name="StopReason">Why it stopped short: blocked, or dropped by a reaction (3B.6).</param>
/// <param name="Disengaging">A Disengage (or an ability move that disengages): it provoked no opportunity attacks.</param>
public sealed record MovementOutcome(
    string CombatantId,
    IReadOnlyList<GridPosition> Path,
    GridPosition FinalPosition,
    bool WasBlocked,
    string? BlockedById,
    string? AbilityId = null,
    StopReason StopReason = StopReason.None,
    bool Disengaging = false);

public enum WastedReason
{
    None,
    /// <summary>
    /// The target is dead, or went down earlier this round (finishing blows must be planned, 3B.5).
    /// Heals: the target is dead, or down and the heal can't revive.
    /// </summary>
    TargetDefeated,
    /// <summary>Melee target was beyond reach after this tick's movement, or attacker or target has no map position.</summary>
    OutOfMeleeReach,
    /// <summary>The target id is not a combatant in this encounter.</summary>
    InvalidTarget,
    /// <summary>Stabilize, or a heal that only targets downed allies: the target wasn't Downed when it resolved.</summary>
    TargetNotDowned,
    /// <summary>Ability: the target was beyond the ability's range after this tick's movement (3B.3).</summary>
    OutOfRange,
    /// <summary>Ability: still on cooldown (planning rejects this; the resolver only guards).</summary>
    OnCooldown,
    /// <summary>Ability: not in the combatant's loadout (planning rejects this; the resolver only guards).</summary>
    NotInLoadout,
    /// <summary>Ability: the target is on the wrong side for the ability's filter (e.g. an ally for an enemy-only attack).</summary>
    InvalidTargetType,
    /// <summary>Ability: nobody matched its targeting when it resolved (3B.3 PR 2).</summary>
    NoTargets,
    /// <summary>Condition: it needed the same ability's attack to hit this target, and it didn't (3B.4).</summary>
    Missed,
    /// <summary>
    /// A wall hid the target from the attacker, healer or caster after this tick's movement (SPRINT_3M M14). Like
    /// range, planning doesn't check it, and an ability's cooldown still starts.
    /// </summary>
    NoLineOfSight,
    /// <summary>
    /// Ability: it needs its user Channeling (SPRINT_3M M18, <see cref="AbilityDefinition.RequiresChanneling"/>) and its
    /// <see cref="AbilityDefinition.Channeled"/> effects didn't trigger. The cooldown still starts.
    /// </summary>
    NotChanneling,
    /// <summary>
    /// The target was Hidden from the attacker or caster when it resolved (3C.3, SPRINT_3C H5): it went into hiding earlier
    /// in the round. Planning never accepts a Hidden enemy as a target in the first place.
    /// </summary>
    TargetHidden,
    /// <summary>Hide: a standing enemy saw the hider when it resolved (3C.3, SPRINT_3C H2).</summary>
    Seen,
    /// <summary>The target left the battle earlier this round (SPRINT_H2_2 E4).</summary>
    TargetEscaped,
    /// <summary>Escape: the escaper was dropped earlier in the same tick (SPRINT_H2_2 E4).</summary>
    Fell,
    /// <summary>Escape: it didn't stand on the map's edge when it resolved, e.g. its move was blocked (SPRINT_H2_2 E4).</summary>
    NotOnEdge,
}

/// <summary>The hit check: the attack hits when <c>D20 + Accuracy</c> is at least <c>TargetDodge</c>.</summary>
/// <param name="Accuracy">Every bonus added to the d20, conditions included.</param>
/// <param name="TargetDodge">The target's Dodge, conditions included.</param>
public sealed record AttackRoll(int D20, int Accuracy, int TargetDodge)
{
    public int Total => D20 + Accuracy;

    /// <summary>The part of <see cref="Accuracy"/> that came from the attacker's conditions (3B.4).</summary>
    public int ConditionAccuracy { get; init; }

    /// <summary>The part of <see cref="TargetDodge"/> that came from the target's conditions (3B.4).</summary>
    public int ConditionDodge { get; init; }

    /// <summary>The part of <see cref="TargetDodge"/> that came from the target's prepared reaction, e.g. Parry (3B.6 PR 3).</summary>
    public int ReactionDodge { get; init; }

    /// <summary>The part of <see cref="Accuracy"/> from the attacker Channeling (SPRINT_3M M18 (d)); not in <see cref="ConditionAccuracy"/>.</summary>
    public int ChannelingAccuracy { get; init; }

    /// <summary>The part of <see cref="TargetDodge"/> from the target Channeling; not in <see cref="ConditionDodge"/>.</summary>
    public int ChannelingDodge { get; init; }

    /// <summary>The part of <see cref="Accuracy"/> from attacking from higher ground (SPRINT_3M M22): +2 or 0.</summary>
    public int HeightAccuracy { get; init; }

    /// <summary>The part of <see cref="Accuracy"/> from attacking while Hidden from the target (SPRINT_3C H6): +2 or 0.</summary>
    public int AmbushAccuracy { get; init; }

    /// <summary>The part of <see cref="Accuracy"/> from the attacker's always-on traits (SPRINT_H2_1 T4); not in <see cref="ConditionAccuracy"/>.</summary>
    public int TraitAccuracy { get; init; }

    /// <summary>The part of <see cref="TargetDodge"/> from the target's always-on traits (T4); not in <see cref="ConditionDodge"/>.</summary>
    public int TraitDodge { get; init; }

    /// <summary>Who to credit <see cref="TraitAccuracy"/> to: the trait's name, or "traits" for several. Null when it's 0.</summary>
    public string? TraitAccuracyName { get; init; }

    /// <summary>Who to credit <see cref="TraitDodge"/> to: the trait's name, or "traits" for several. Null when it's 0.</summary>
    public string? TraitDodgeName { get; init; }
}

/// <param name="TargetHpBefore">Target HP at the start of this tick's attack phase.</param>
/// <param name="TargetHpAfter">Target HP after all of this tick's damage was netted.</param>
/// <param name="TargetDefeated">Target was defeated by this tick's attack phase.</param>
/// <param name="Roll">The hit check, or null for a wasted attack (nothing was rolled).</param>
/// <param name="TargetStatus">The target's status after this tick's attacks (3B.5): Downed or Dead if it fell.</param>
/// <param name="FinishingBlow">The target was already Downed or Stable: a hit kills it outright, with no damage roll.</param>
/// <param name="AbilityId">The ability that made this attack, or null for a basic melee / ranged attack (3B.3).</param>
/// <param name="MoveBonus">Damage included in <paramref name="Damage"/> because the ability moved the caster far enough (Charge's <see cref="DamageSpec.BonusIfMoved"/>).</param>
/// <param name="ConditionDamage">How much conditions changed <paramref name="Damage"/> (3B.4): the attacker's damage
/// dealt plus the target's damage taken, signed (−6 resisted, +2 marked).</param>
/// <param name="InterceptedFromId">The attack was meant for this combatant; an Intercept made it on <paramref name="TargetId"/> instead (3B.6 PR 3).</param>
public sealed record AttackOutcome(
    string AttackerId,
    string TargetId,
    ActionType AttackType,
    bool Hit,
    int Damage,
    bool IsCrit,
    int TargetHpBefore,
    int TargetHpAfter,
    bool TargetDefeated,
    WastedReason WastedReason,
    AttackRoll? Roll = null,
    CombatantStatus TargetStatus = CombatantStatus.Standing,
    bool FinishingBlow = false,
    string? AbilityId = null,
    int MoveBonus = 0,
    int ConditionDamage = 0,
    string? InterceptedFromId = null)
{
    public bool Wasted => WastedReason != WastedReason.None;

    /// <summary>
    /// The target dodged or blocked it (stamina rules mode, SPRINT_STAMINA_PROTOTYPE T6). <see cref="Hit"/> is then false,
    /// though a blocked attack can still do some <see cref="Damage"/>.
    /// </summary>
    public DefenceResult Defended { get; init; }

    /// <summary>Stamina it cost the target: the dodge, or the impact its poise didn't absorb.</summary>
    public int StaminaDamage { get; init; }

    /// <summary>The part of <see cref="Damage"/> from the target being Winded, before armour.</summary>
    public int WindedDamage { get; init; }

    /// <summary>Damage the target's armour and block took off.</summary>
    public int DamageAbsorbed { get; init; }

    /// <summary>
    /// How much Channeling changed <see cref="Damage"/> (SPRINT_3M M18 (d)): the attacker's damage dealt plus the target's
    /// damage taken from Channeling, signed. Not in <see cref="ConditionDamage"/>.
    /// </summary>
    public int ChannelingDamage { get; init; }

    /// <summary>
    /// How much always-on traits changed <see cref="Damage"/> (SPRINT_H2_1 T4): the attacker's damage dealt plus the target's
    /// damage taken from traits, signed. Not in <see cref="ConditionDamage"/> or <see cref="ChannelingDamage"/>.
    /// </summary>
    public int TraitDamage { get; init; }

    /// <summary>Who to credit <see cref="TraitDamage"/> to: the trait's name, or "traits" for several. Null when it's 0.</summary>
    public string? TraitDamageName { get; init; }

    /// <summary>
    /// Extra damage for attacking from hiding (SPRINT_H2_1 T8: the attacker's <see cref="CombatProfile.AmbushDamageBonus"/>),
    /// part of <see cref="Damage"/> before the target's damage taken. 0 when not from hiding.
    /// </summary>
    public int AmbushDamage { get; init; }
}

/// <summary>One heal on one target (3B.3), resolved in the Attacks phase with the tick's damage.</summary>
/// <param name="Amount">HP rolled (die + bonus), before netting and the MaxHp cap; 0 when wasted.</param>
/// <param name="TargetHpBefore">Target HP at the start of this tick's attack phase.</param>
/// <param name="TargetHpAfter">Target HP after all of this tick's damage and healing was netted (capped at MaxHp).</param>
/// <param name="Revived">The target was Downed or Stable and is standing again.</param>
/// <param name="TargetStatus">The target's status after this tick's attacks and heals.</param>
public sealed record HealOutcome(
    string HealerId,
    string TargetId,
    string AbilityId,
    int Amount,
    int TargetHpBefore,
    int TargetHpAfter,
    bool Revived,
    WastedReason WastedReason,
    CombatantStatus TargetStatus = CombatantStatus.Standing)
{
    public bool Wasted => WastedReason != WastedReason.None;

    /// <summary>The part of <see cref="Amount"/> from the healer Channeling (a Mender's healing done, SPRINT_3M M17).</summary>
    public int ChannelingHealing { get; init; }
}

public enum EffectType
{
    Defend,
    Stabilize,
}

/// <param name="TargetId">Stabilize: who was being stabilized.</param>
/// <param name="WastedReason">Stabilize: why it did nothing (None when it worked).</param>
public sealed record EffectOutcome(
    string CombatantId,
    EffectType Type,
    string? TargetId = null,
    WastedReason WastedReason = WastedReason.None)
{
    public bool Wasted => WastedReason != WastedReason.None;
}
