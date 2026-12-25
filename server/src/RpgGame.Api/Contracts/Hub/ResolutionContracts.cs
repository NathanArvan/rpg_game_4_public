namespace RpgGame.Api.Contracts.Hub;

/// <param name="RevivedCombatantIds">
/// Combatants who were down when the round started and are standing again, healed back up (3B.3).
/// They plan and lock in from the next round.
/// </param>
/// <param name="ExpiredConditions">Conditions that ran out at the end of the round (3B.4).</param>
/// <param name="Periodic">Periodic damage and healing at the end of the round, before bleedout (3B.4 PR 2):
/// combatant order, then the order the conditions were applied.</param>
/// <param name="UnusedReactions">Prepared reactions still watching at the end of the round: they never fired (3B.6).</param>
/// <param name="Fogged">
/// This copy is a player's view of a fogged encounter (3C PR 2, SPRINT_3C V7): it holds only what their characters saw.
/// An enemy is on screen only at the steps its move's <see cref="MovementResult.PathSteps"/> or a tick's
/// <see cref="TickResult.Sightings"/> give; attacks from or into the fog have a null attacker or target. False for the GM
/// and when fog of war is off: the full round.
/// </param>
/// <param name="StaminaRecovered">Stamina rules only (SPRINT_STAMINA_PROTOTYPE); null without them.</param>
public record ResolutionPayload(
    IReadOnlyList<TickResult> Ticks,
    int NewRoundNumber,
    IReadOnlyList<string> DefeatedCombatantIds,
    IReadOnlyList<PlanningCombatantDto> UpdatedCombatants,
    IReadOnlyList<CombatantQueueDto> Queues,
    IReadOnlyList<BleedoutResultDto> EndOfRound,
    IReadOnlyList<string>? RevivedCombatantIds = null,
    IReadOnlyList<ExpiredConditionDto>? ExpiredConditions = null,
    IReadOnlyList<PeriodicResultDto>? Periodic = null,
    IReadOnlyList<UnusedReactionDto>? UnusedReactions = null,
    bool Fogged = false,
    IReadOnlyList<StaminaRecoveredDto>? StaminaRecovered = null);

/// <summary>Stamina a combatant got back at the end of the round (stamina rules, SPRINT_STAMINA_PROTOTYPE T4).</summary>
/// <param name="Stamina">Its stamina afterwards.</param>
public record StaminaRecoveredDto(string CombatantId, string CombatantName, int Amount, int Stamina, string FeedText);

/// <summary>A combatant's stamina after a tick that changed it (stamina rules, SPRINT_STAMINA_PROTOTYPE P4).</summary>
/// <param name="Winded">It ran out this tick: no attacks and no defence until it recovers.</param>
/// <param name="Staggered">A blow did it: it also loses its next action this round.</param>
/// <param name="FeedText">Set when it became Winded or Staggered.</param>
public record StaminaChangeDto(
    string CombatantId, string CombatantName, int Before, int Stamina, bool Winded, bool Staggered, string? FeedText);

/// <summary>A prepared reaction that was watching at the end of the round and never fired (3B.6). No AP refund.</summary>
public record UnusedReactionDto(
    string CombatantId,
    string CombatantName,
    string AbilityId,
    string AbilityName,
    string FeedText);

/// <summary>
/// End of round for a combatant who was already downed when it started (3B.5): one bleedout
/// round fewer, or dead if none are left.
/// </summary>
public record BleedoutResultDto(
    string CombatantId,
    string CombatantName,
    int RoundsLeft,
    bool Died,
    string FeedText);

/// <summary>
/// The action queue a combatant resolved this round (cut to what its AP covers). Action i
/// resolved in tick i, unless the combatant was defeated before then. In a fogged copy (3C PR 2) an enemy's queue holds
/// only the actions of ticks in which the viewer saw it, each with its <see cref="QueuedActionDto.Tick"/>.
/// </summary>
public record CombatantQueueDto(
    string CombatantId,
    string CombatantName,
    int MaxAp,
    IReadOnlyList<QueuedActionDto> Actions);

/// <param name="AbilityId">For "ability": which ability (3B.3).</param>
/// <param name="TargetCombatantIds">For an ability with several chosen targets.</param>
/// <param name="Tick">The tick it resolved in (3C PR 2): set only in a fogged copy, where an enemy's unseen actions are
/// left out; null means its position in the queue.</param>
public record QueuedActionDto(
    string Type,
    int ApCost,
    string? TargetCombatantId,
    PositionDto? TargetCell,
    string? AbilityId = null,
    IReadOnlyList<string>? TargetCombatantIds = null,
    int? Tick = null);

/// <param name="AbilityUses">Abilities used this tick, one per activation, in plan order (3B.3).</param>
/// <param name="Heals">Heals this tick, resolved with the attacks and netted with their damage (3B.3).</param>
/// <param name="Conditions">Conditions applied this tick (3B.4): Defend's Guarded at the start of the tick,
/// then abilities' conditions in the Effects phase.</param>
/// <param name="Reactions">Reactions this tick (3B.6), in resolution order: by movement step, then mover, then reactor.</param>
/// <param name="Watching">Combatants whose prepared reaction started watching at the start of this tick (3B.6).</param>
/// <param name="Sightings">In a fogged copy (3C PR 2): enemies that didn't move this tick but were seen at some moment of
/// it, with where they stood and when. Null in the full round.</param>
/// <param name="CallOuts">Call Outs this tick (3C.2, SPRINT_3C S2), in plan order; null when there were none. In a fogged
/// copy an ally's carries what it reported; an enemy's (seen calling) only "shouts a warning".</param>
/// <param name="Stamina">Whose stamina changed (stamina rules only; null otherwise).</param>
/// <param name="Escapes">Who left the battle, or tried to (SPRINT_H2_2 E8); null when nobody did.</param>
public record TickResult(
    int TickIndex,
    IReadOnlyList<MovementResult> Movements,
    IReadOnlyList<AttackResult> Attacks,
    IReadOnlyList<EffectResult> Effects,
    IReadOnlyList<AbilityUseResult>? AbilityUses = null,
    IReadOnlyList<HealResult>? Heals = null,
    IReadOnlyList<ConditionResult>? Conditions = null,
    IReadOnlyList<BlockedActionResult>? Blocked = null,
    IReadOnlyList<ReactionResult>? Reactions = null,
    IReadOnlyList<WatchingResult>? Watching = null,
    IReadOnlyList<SightingDto>? Sightings = null,
    IReadOnlyList<CallOutResult>? CallOuts = null,
    IReadOnlyList<HideResult>? Hides = null,
    IReadOnlyList<RevealedResult>? Revealed = null,
    IReadOnlyList<SpottedResult>? Spotted = null,
    IReadOnlyList<StaminaChangeDto>? Stamina = null,
    IReadOnlyList<EscapeResultDto>? Escapes = null);

/// <summary>
/// An Escape (SPRINT_H2_2 E8), at the end of the tick's Effects phase: the combatant left the battle, or
/// <paramref name="WastedReason"/> says why it didn't ("fell", "not_on_edge"). A null list when there were none.
/// </summary>
public record EscapeResultDto(string CombatantId, string CombatantName, string? WastedReason, string FeedText);

/// <summary>A Hide attempt (3C PR 4, SPRINT_3C H2), in the Effects phase. Null lists when there were none.</summary>
/// <param name="SeenById">The enemy that saw the hider (it failed), or null when it worked or the viewer doesn't know who.</param>
public record HideResult(
    string CombatantId,
    string CombatantName,
    bool Success,
    string? SeenById,
    string? SeenByName,
    string FeedText);

/// <summary>
/// A Hidden combatant giving itself away (3C PR 4, SPRINT_3C H4) by attacking, putting a condition on an enemy, or a
/// prepared reaction firing: "Goblin Lurker springs from hiding!".
/// </summary>
/// <param name="Step">The movement step of the reaction that revealed it (from 1), or 0 for the Attack / Effects phase.</param>
public record RevealedResult(string CombatantId, string CombatantName, int Step, string FeedText);

/// <summary>
/// A Hidden combatant spotted at the end of a tick (3C PR 4, SPRINT_3C H3): "Kestrel spots Goblin Lurker!". From the
/// next tick on it's visible to the spotter's whole side.
/// </summary>
/// <param name="SpotterId">Who spotted it; null when the viewer doesn't know (the Hidden side's view of an unseen spotter).</param>
/// <param name="Roll">The d20 (null for an automatic spot by an adjacent enemy); the check is d20 + Perception ≥ 15.</param>
public record SpottedResult(
    string HiddenId,
    string HiddenName,
    string? SpotterId,
    string? SpotterName,
    int? Roll,
    int Perception,
    bool Automatic,
    string FeedText);

/// <summary>
/// A Call Out (3C.2, SPRINT_3C S2): what the caller saw at the tick's Attack-phase moment, reported to every ally. Resolves
/// in the Effects phase; it changes nothing in the fight. The reported enemies turn into last known positions on the allies'
/// maps (<see cref="PlanningPhaseStartedPayload.Intel"/>).
/// </summary>
/// <param name="Reported">The enemies reported, in combatant order; empty for one that saw nothing, and for an enemy's Call Out
/// in a player's copy (they only hear the warning).</param>
public record CallOutResult(
    string CallerId,
    string CallerName,
    IReadOnlyList<ReportedEnemyDto> Reported,
    string FeedText);

/// <summary>One enemy a Call Out reported: where it stood and its status ("standing", "downed", …) then.</summary>
public record ReportedEnemyDto(string CombatantId, string Name, PositionDto Position, string Status);

/// <summary>
/// An enemy that stood still this tick and that the viewer saw at some moment of it (3C PR 2, SPRINT_3C V6): typically
/// because one of the viewer's characters walked into view of it. Moving enemies are in the tick's movements instead.
/// </summary>
/// <param name="Steps">The movement steps at which it was seen: 0 = the start of the tick, s = after the s-th step.</param>
/// <param name="SeenAfterMovement">Seen at the tick's Attack phase (after its movement).</param>
public record SightingDto(
    string CombatantId,
    string CombatantName,
    PositionDto Position,
    IReadOnlyList<int> Steps,
    bool SeenAfterMovement);

/// <summary>
/// One reaction (3B.6): <see cref="ReactorId"/> reacted to <see cref="TriggerId"/>. An opportunity attack fires when the
/// trigger steps out of the reactor's reach; a prepared one when its trigger is met.
/// </summary>
/// <param name="Kind">"opportunity" or "prepared".</param>
/// <param name="AbilityId">The prepared ability that fired; null for an opportunity attack.</param>
/// <param name="Step">The movement step it fired on, from 1 (the trigger's first step is 1); 0 for one that fired outside movement.</param>
/// <param name="Attack">The attack it made, if any. Its target HP is the HP after that step's reactions.</param>
/// <remarks>In a fogged copy (3C PR 2) a side the viewer didn't see is null: the reactor ("an unseen enemy") or the trigger.</remarks>
public record ReactionResult(
    string? ReactorId,
    string? ReactorName,
    string? TriggerId,
    string? TriggerName,
    string Kind,
    string? AbilityId,
    string? AbilityName,
    int Step,
    AttackResult? Attack,
    string FeedText);

/// <summary>
/// A combatant whose prepared reaction started watching at the start of this tick (3B.6): it watches until it fires, the
/// combatant falls or is Stunned, or the round ends. Its cooldown has started.
/// </summary>
public record WatchingResult(
    string CombatantId,
    string CombatantName,
    string AbilityId,
    string AbilityName,
    string FeedText);

/// <summary>
/// A queued action a condition stopped this tick (3B.4 PR 3): a Stunned combatant's action, or a Rooted
/// combatant's move. It didn't resolve (a blocked ability starts no cooldown).
/// </summary>
/// <param name="ActionType">The blocked action's wire type ("move", "melee_attack", "ability", …).</param>
/// <param name="AbilityId">For a blocked ability, which one.</param>
/// <param name="Block">"all" (can't act) or "move" (can't move).</param>
public record BlockedActionResult(
    string CombatantId,
    string CombatantName,
    string ActionType,
    string? AbilityId,
    string ConditionId,
    string ConditionName,
    string Block,
    string FeedText);

/// <summary>One heal on one target (3B.3).</summary>
/// <param name="Amount">HP rolled, before netting and the max-HP cap; 0 when wasted.</param>
/// <param name="TargetNewHp">Target HP after the tick's damage and healing.</param>
/// <param name="Revived">The target was down and is standing again.</param>
/// <param name="TargetStatus">"standing", "downed", "stable" or "dead" after the tick.</param>
/// <param name="WastedReason">Why it did nothing ("out_of_range", "no_line_of_sight", "target_defeated", …), or null.</param>
/// <remarks>In a fogged copy (3C PR 2) a side the viewer didn't see is null; an unseen target's HP and amount are 0.</remarks>
public record HealResult(
    string? HealerId,
    string? HealerName,
    string? TargetId,
    string? TargetName,
    string AbilityId,
    int Amount,
    int TargetNewHp,
    bool Revived,
    string TargetStatus,
    string? WastedReason,
    string FeedText,
    int ChannelingHealing = 0);

/// <param name="AbilityId">The ability that made this move (Dash, Charge), or null for a plain move (3B.3).</param>
/// <param name="StopReason">"none", "blocked" (someone in the way) or "fell" (a reaction dropped it mid-path, 3B.6).</param>
/// <param name="Disengaging">A Disengage: it provoked no opportunity attacks (3B.6).</param>
/// <param name="FinalPosition">Where it ended. Null in a fogged copy (3C PR 2) when the viewer didn't see it there after the
/// tick's movement.</param>
/// <param name="PathSteps">
/// In a fogged copy (3C PR 2), for an enemy: the step of each <paramref name="Path"/> cell (0 = the start of the tick). Only
/// the steps at which the viewer saw it are kept, including steps after its move ended (it stands on its last cell), so
/// a step missing between two kept ones is a gap in sight. Null = the whole path, one cell per step.
/// </param>
public record MovementResult(
    string CombatantId,
    string CombatantName,
    IReadOnlyList<PositionDto> Path,
    PositionDto? FinalPosition,
    bool WasBlocked,
    string? BlockedByCombatantId,
    string? AbilityId = null,
    string StopReason = "none",
    bool Disengaging = false,
    IReadOnlyList<int>? PathSteps = null);

/// <param name="AbilityId">The ability that made this attack, or null for a basic attack (3B.3).</param>
/// <param name="MoveBonus">Damage included in <paramref name="Damage"/> because the ability moved its caster far enough (Charge).</param>
/// <param name="ConditionDamage">How much conditions changed <paramref name="Damage"/>, signed: the attacker's damage dealt plus
/// the target's damage taken (3B.4).</param>
/// <param name="InterceptedFromId">The attack was meant for this combatant and an Intercept took it (3B.6 PR 3; null until then).</param>
/// <param name="TraitDamage">How much always-on traits changed <paramref name="Damage"/>, signed: the attacker's damage dealt plus the
/// target's damage taken (H2.1, SPRINT_H2_1 T4). Not in <paramref name="ConditionDamage"/> or <paramref name="ChannelingDamage"/>.</param>
/// <param name="TraitDamageName">Who <paramref name="TraitDamage"/> is credited to: the trait's name, or "traits" for several; null when 0.</param>
/// <param name="AmbushDamage">Extra damage in <paramref name="Damage"/> for attacking from hiding (H2.1, SPRINT_H2_1 T8: Ambusher).</param>
/// <param name="Defended">"dodged" or "blocked" (stamina rules, SPRINT_STAMINA_PROTOTYPE T6): then <paramref name="Hit"/> is
/// false, though a blocked attack can still do some <paramref name="Damage"/>. Null otherwise.</param>
/// <param name="StaminaDamage">Stamina it cost the target.</param>
/// <param name="WindedDamage">The part of <paramref name="Damage"/> from the target being Winded.</param>
/// <param name="DamageAbsorbed">Damage the target's armour and block took off.</param>
/// <remarks>
/// In a fogged copy (3C PR 2) a side the viewer didn't see is null. An unseen attacker ("an unseen enemy") leaves its
/// ability and bonuses out, and the roll keeps only the d20 and the total accuracy. An unseen target (a shot into the fog)
/// leaves only hit or miss: no damage, HP or status, and no dodge on the roll.
/// </remarks>
public record AttackResult(
    string? AttackerId,
    string? AttackerName,
    string? TargetId,
    string? TargetName,
    string AttackType,
    bool Hit,
    int Damage,
    int TargetNewHp,
    bool TargetDefeated,
    bool Wasted,
    string FeedText,
    AttackRollDto? Roll,
    string? WastedReason,
    string TargetStatus,
    bool FinishingBlow,
    string? AbilityId = null,
    int MoveBonus = 0,
    int ConditionDamage = 0,
    string? InterceptedFromId = null,
    int ChannelingDamage = 0,
    int TraitDamage = 0,
    string? TraitDamageName = null,
    int AmbushDamage = 0,
    string? Defended = null,
    int StaminaDamage = 0,
    int WindedDamage = 0,
    int DamageAbsorbed = 0);

/// <summary>The hit check: hit when D20 + Accuracy ≥ TargetDodge. Null on a wasted attack.</summary>
/// <param name="Accuracy">Everything added to the d20, conditions included.</param>
/// <param name="TargetDodge">The target's Dodge, conditions included.</param>
/// <param name="ConditionAccuracy">The part of <paramref name="Accuracy"/> from the attacker's conditions (3B.4).</param>
/// <param name="ConditionDodge">The part of <paramref name="TargetDodge"/> from the target's conditions (3B.4).</param>
/// <param name="ReactionDodge">The part of <paramref name="TargetDodge"/> from a prepared reaction such as Parry (3B.6 PR 3; 0 until then).</param>
/// <param name="HeightAccuracy">The part of <paramref name="Accuracy"/> from attacking from higher ground (3M PR 6): 2 or 0.</param>
/// <param name="AmbushAccuracy">The part of <paramref name="Accuracy"/> from attacking from hiding (3C PR 4): 2 or 0.</param>
/// <param name="TraitAccuracy">The part of <paramref name="Accuracy"/> from the attacker's always-on traits (H2.1, SPRINT_H2_1 T4).</param>
/// <param name="TraitDodge">The part of <paramref name="TargetDodge"/> from the target's always-on traits.</param>
/// <param name="TraitAccuracyName">Who <paramref name="TraitAccuracy"/> is credited to: the trait's name, or "traits" for several; null when 0.</param>
/// <param name="TraitDodgeName">Who <paramref name="TraitDodge"/> is credited to; null when 0.</param>
public record AttackRollDto(
    int D20,
    int Accuracy,
    int TargetDodge,
    int ConditionAccuracy = 0,
    int ConditionDodge = 0,
    int ReactionDodge = 0,
    int ChannelingAccuracy = 0,
    int ChannelingDodge = 0,
    int HeightAccuracy = 0,
    int AmbushAccuracy = 0,
    int TraitAccuracy = 0,
    int TraitDodge = 0,
    string? TraitAccuracyName = null,
    string? TraitDodgeName = null);

/// <param name="TargetCombatantId">Stabilize: who was being stabilized.</param>
/// <param name="WastedReason">Stabilize: why it did nothing ("target_not_downed", "out_of_melee_reach", …), or null.</param>
public record EffectResult(
    string CombatantId,
    string EffectType,
    string Description,
    string? TargetCombatantId,
    string? WastedReason);
