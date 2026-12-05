namespace RpgGame.Api.Contracts.Maps;

/// <summary>A map file the GM can pick for an encounter (3M.2, SPRINT_3M M7). Served by GET /api/maps.</summary>
public record MapSummaryDto(
    string Id,
    string Name,
    string Description,
    int Width,
    int Height);
