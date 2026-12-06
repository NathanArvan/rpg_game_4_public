namespace RpgGame.Api.Contracts.Hub;

public record PositionDto(int X, int Y);

/// <summary>A terrain type the map can use (SPRINT_3M M20): floor and wall in 3M PR 2.</summary>
/// <param name="Code">The character used in <see cref="MapDto.Terrain"/> rows.</param>
/// <param name="MoveCost">Movement points to step in; null when it blocks movement.</param>
public record TerrainTypeDto(string Code, string Name, int? MoveCost, bool BlocksMovement, bool BlocksSight);

/// <summary>A ley point as authored in the map file (SPRINT_3M M15, 3M PR 4).</summary>
/// <param name="Shape">"point", "area", "line" or "all".</param>
/// <param name="At">Centre of a point or area.</param>
/// <param name="Radius">Chebyshev radius of an area.</param>
/// <param name="Path">Waypoints of a line.</param>
public record LeyPointDto(string Id, string Shape, int Power, string? Aspect, PositionDto? At, int? Radius, List<PositionDto>? Path);

/// <summary>The aspects and which pairs oppose each other (SPRINT_3M M15 (a), 3M PR 4).</summary>
public record AspectsDto(List<string> Names, List<List<string>> Opposed);

/// <summary>
/// The battlefield as sent on <c>EncounterStarted</c>. Carries every map field of Phase 3M (SPRINT_3M M6), so the payload
/// changes once: fields are empty or null until the PR that fills them.
/// </summary>
/// <param name="Positions">Where everyone the receiver may know about stands (with fog of war: allies and seen enemies, 3C).</param>
/// <param name="MapId">The map file it came from, or null for a blank map (3M PR 2).</param>
/// <param name="MapName">The map's name, or null for a blank map.</param>
/// <param name="Terrain">One row string per y, top first; one character per cell, a code from <see cref="TerrainTypes"/>.</param>
/// <param name="TerrainTypes">The terrain table (codes, names, costs, flags).</param>
/// <param name="Heights">Height level (0–9) of each cell, by row then column (3M PR 6); null for a flat map.</param>
/// <param name="LeyPoints">The map's ley points as authored (3M PR 4); empty for none.</param>
/// <param name="Aspects">The aspect table (3M PR 4): sent on every map.</param>
public record MapDto(
    int GridWidth,
    int GridHeight,
    Dictionary<string, PositionDto> Positions,
    string? MapId,
    string? MapName,
    List<string> Terrain,
    List<TerrainTypeDto> TerrainTypes,
    List<List<int>>? Heights,
    List<LeyPointDto> LeyPoints,
    AspectsDto? Aspects);
