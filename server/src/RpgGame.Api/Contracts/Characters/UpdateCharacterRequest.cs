namespace RpgGame.Api.Contracts.Characters;

/// <summary>Renames a character. The class never changes (Q8); choices change through level-ups (H2.5).</summary>
public record UpdateCharacterRequest(string Name);
