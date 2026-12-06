namespace RpgGame.Api.Contracts.Hub;

/// <param name="Combatants">Everyone the receiver may know about: with fog of war, allies and the enemies they see (3C).</param>
/// <param name="FogOfWar">Fog of war is on (3C, SPRINT_3C V5): the client fogs cells its side doesn't see.</param>
/// <param name="IntelSharing">How allies share what they see (3C.2, SPRINT_3C S1): "shared" (every player sees what any
/// party member sees) or "callout" (each sees through their own characters, plus what allies Call Out). "shared" with no fog.</param>
public record EncounterStartedPayload(
    string EncounterId,
    List<CombatantDto> Combatants,
    MapDto Map,
    bool FogOfWar = false,
    string IntelSharing = "shared");
