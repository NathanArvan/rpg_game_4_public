namespace RpgGame.Api.Contracts.Characters;

/// <summary>A new level-1 character of a class, at full HP (H2.1, SPRINT_H2_1 P2).</summary>
/// <param name="ClassId">A class id from GET /api/classes.</param>
public record CreateCharacterRequest(string Name, string ClassId);
