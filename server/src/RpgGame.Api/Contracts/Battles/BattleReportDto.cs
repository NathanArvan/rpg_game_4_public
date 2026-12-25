namespace RpgGame.Api.Contracts.Battles;

/// <summary>A page of the caller's past battles, newest first (H2.2b, SPRINT_H2_2B P6).</summary>
public record BattleListDto(IReadOnlyList<BattleSummaryDto> Battles, int Total, int Page, int PageSize);

/// <param name="Name">The campaign's name ("Quick Battle — Skirmish").</param>
/// <param name="WinningSide"><c>party</c>, <c>enemy</c>, <c>draw</c>, <c>retreat</c> or <c>abandoned</c>.</param>
/// <param name="MyCharacters">The names of the party combatants the caller controlled.</param>
public record BattleSummaryDto(
    Guid EncounterId, string Name, string? PresetId, string? MapId, string? MapName, string WinningSide, int Rounds,
    DateTimeOffset EndedAt, IReadOnlyList<string> MyCharacters);

/// <summary>A battle's full report, as this caller may see it (P7).</summary>
/// <param name="Combatants">In combatant order. In a fogged battle, a player gets the enemies the party never saw as one
/// last row, "Unseen enemies" (<see cref="BattleCombatantDto.Unseen"/>).</param>
public record BattleReportDto(
    Guid EncounterId, string Name, string? PresetId, string? MapId, string? MapName, bool FogOfWar, string WinningSide,
    int Rounds, DateTimeOffset StartedAt, DateTimeOffset EndedAt, IReadOnlyList<BattleCombatantDto> Combatants,
    IReadOnlyList<BattleRoundDto> RoundDetails);

/// <param name="Id">The combatant's id, or <c>unseen</c>.</param>
/// <param name="Side"><c>party</c> or <c>enemy</c>.</param>
/// <param name="Status">At the end: <c>standing</c>, <c>downed</c>, <c>stable</c> or <c>dead</c>. Null for "Unseen enemies",
/// like its HP and profile.</param>
/// <param name="Insights">Up to three lines about a party character's choices, the most telling first (I1); empty for enemies.</param>
public record BattleCombatantDto(
    string Id, string Name, string Side, bool IsMine, bool Unseen, string? ProfileId, string? ProfileName, string? Status,
    int? StartHp, int? EndHp, int? MaxHp, BattleStatsDto Stats, IReadOnlyList<BattleInsightDto> Insights);

/// <param name="Rule">Which rule it came from, e.g. <c>wasted_attacks</c> (<c>BattleInsights</c>).</param>
/// <param name="Tone"><c>good</c>, <c>bad</c> or <c>neutral</c>.</param>
/// <param name="Text">"High ground turned 2 misses into hits."</param>
public record BattleInsightDto(string Rule, string Tone, string Text);

/// <summary>One round, by combatant (the same ids as the report's).</summary>
public record BattleRoundDto(int RoundNumber, IReadOnlyList<BattleRoundCombatantDto> Combatants);

public record BattleRoundCombatantDto(string Id, int DamageDealt, int DamageTaken, int HealingDone, int Falls);

/// <summary>
/// The counters of <c>RpgGame.Rules.CombatantStats</c>, where each is defined. Hit % = <see cref="Hits"/> ÷
/// <see cref="AttacksRolled"/>; dodge % = <see cref="MissesAgainst"/> ÷ <see cref="AttacksAgainst"/>.
/// </summary>
/// <param name="D20Average">The average attack d20, or null without a roll.</param>
/// <param name="D20Counts">How often each number came up: 20 entries, from 1 to 20.</param>
public record BattleStatsDto(
    int AttacksRolled, int Hits, double ExpectedHits, IReadOnlyList<WastedCountDto> AttacksWasted,
    int DamageDealt, int Overkill, int PeriodicDamage, int DamageToAllies, int BiggestHit, int FallsCaused, int FinishingBlows,
    double? D20Average, IReadOnlyList<int> D20Counts,
    int AttacksAgainst, int MissesAgainst, double ExpectedHitsAgainst, int DamageTaken, int Falls,
    int AttacksIntercepted, int DamageIntercepted,
    int HealingDone, int Overheal, int HealingReceived, int Revives, int Stabilizes, int ConditionsApplied, int ConditionsResisted,
    int ApAvailable, int ApSpent, int ApWasted, int ActionsBlocked, int CellsMoved, int RoundsStanding,
    int OpportunityAttacksMade, int OpportunityDamageDealt, int OpportunityAttacksProvoked, int OpportunityDamageTaken,
    int ReactionsPrepared, int ReactionsFired,
    IReadOnlyList<ActionStatsDto> Actions, IReadOnlyList<SwingDto> Swings);

/// <param name="Reason">A wasted reason as in <c>AttackResult.wastedReason</c> ("no_line_of_sight").</param>
public record WastedCountDto(string Reason, int Count);

/// <param name="Id">An ability id, <c>melee_attack</c>, <c>ranged_attack</c> or <c>opportunity_attack</c>.</param>
public record ActionStatsDto(string Id, string Name, int Uses, int Rolled, int Hits, int Wasted, int Damage, int Healing);

/// <summary>Attack results one modifier decided: without it, each would have gone the other way (SPRINT_H2_2B M6).</summary>
/// <param name="Modifier"><c>high_ground</c>, <c>ambush</c>, <c>channeling</c>, <c>conditions</c>, <c>traits</c> or
/// <c>reaction</c> (Parry).</param>
public record SwingDto(string Modifier, int HitsGained, int HitsLost, int HitsAvoided, int HitsSuffered);
