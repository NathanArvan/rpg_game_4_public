namespace RpgGame.Api.Contracts.Hub;

/// <param name="WinningSide">"party", "enemy", "draw" (both sides defeated in the same round), "retreat" (nobody
/// in the party is left standing on the map, and at least one escaped, SPRINT_H2_2 E6), or "abandoned" (the GM ended
/// it with ⏹ End encounter: nothing is written back to the characters, H2.1 SPRINT_H2_1 P5).</param>
/// <param name="FinalRoundNumber">The last round that was resolved (abandoned: the round it was in).</param>
/// <param name="Results">What the battle left on each persistent character (SPRINT_H2_1 R3), in combatant order. Empty in
/// Quick Battle (no characters) and when the battle was abandoned (nothing is written back).</param>
public record EncounterEndedPayload(
    Guid EncounterId,
    string WinningSide,
    int FinalRoundNumber,
    IReadOnlyList<CharacterResultDto> Results);

/// <summary>One character's result (SPRINT_H2_1 R1, R3): "Mira 12 / 14 HP", "Bram 1 / 21 HP — injured (−2 max HP)".</summary>
/// <param name="HpBefore">HP at the start of the battle.</param>
/// <param name="HpAfter">HP now, as saved on the character.</param>
/// <param name="MaxHp">Max HP now, after any injury the battle gave it.</param>
/// <param name="InjuriesGained">An injury for ending the battle Downed, Stable or Dead, two when left behind in a retreat (none
/// past 3 in all).</param>
/// <param name="MaxHpLost">What the injuries took off max HP (0 without any).</param>
/// <param name="LeftBehind">Down when the rest of the party retreated (SPRINT_H2_2 E7).</param>
public record CharacterResultDto(
    string CharacterId,
    string Name,
    int HpBefore,
    int HpAfter,
    int MaxHp,
    int InjuriesGained,
    int MaxHpLost,
    bool LeftBehind = false);
