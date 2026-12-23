namespace RpgGame.Api.Contracts.Hub;

/// <param name="WinningSide">"party", "enemy", "draw" (both sides defeated in the same round), or "abandoned" (the GM ended
/// it with ⏹ End encounter: nothing is written back to the characters, H2.1 SPRINT_H2_1 P5).</param>
/// <param name="FinalRoundNumber">The last round that was resolved (abandoned: the round it was in).</param>
public record EncounterEndedPayload(Guid EncounterId, string WinningSide, int FinalRoundNumber);
