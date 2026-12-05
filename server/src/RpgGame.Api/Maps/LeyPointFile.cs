using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Rules;

namespace RpgGame.Api.Maps;

/// <summary>
/// A map file's <c>leyPoints</c> (3M.5, SPRINT_3M M15): validated into Rules specs, stored as authored in the Redis map entry
/// and sent as authored on <see cref="MapDto.LeyPoints"/>. The authored list is the source of truth everywhere; the per-cell
/// lookup is rebuilt from it (<see cref="BattleMap.WithLeyPoints"/>, the client's <c>ley-field.ts</c>).
/// </summary>
public static class LeyPointFile
{
    /// <summary>Largest radius of an "area" ley point.</summary>
    public const int MaxRadius = 3;

    /// <summary>
    /// Checks a map's ley points (M15): unique ids, a known shape, power 1–3, a known aspect, an 'at' on the map for points and
    /// areas, a radius 1–3 for areas, at least two waypoints on the map for lines, and at least one floor cell each. Overlaps
    /// are allowed. <paramref name="fail"/> throws.
    /// </summary>
    public static List<LeyPointSpec> Validate(List<LeyPointFileDto>? points, BattleMap map, Func<string, string> fail)
    {
        var specs = new List<LeyPointSpec>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in points ?? [])
        {
            var id = p.Id?.Trim() ?? "";
            string Fail(string message) => fail($"ley point '{(id.Length == 0 ? "?" : id)}': {message}");
            if (id.Length == 0) Fail("'id' is required");
            if (!ids.Add(id)) Fail("two ley points use this id");
            var shapeText = p.Shape?.Trim().ToLowerInvariant() ?? "";
            if (shapeText is not ("point" or "area" or "line" or "all")) Fail("'shape' must be \"point\", \"area\", \"line\" or \"all\"");
            var shape = Enum.Parse<LeyShape>(shapeText, ignoreCase: true);
            if (p.Power is not (>= 1 and <= RulesConfig.MaxLeyPointPower)) Fail($"'power' must be between 1 and {RulesConfig.MaxLeyPointPower}");
            var aspect = p.Aspect?.Trim().ToLowerInvariant();
            if (aspect is not null && !RulesConfig.Aspects.Contains(aspect))
                Fail($"'aspect' '{p.Aspect}' isn't an aspect ({string.Join(", ", RulesConfig.Aspects)})");

            GridPosition Cell(int[]? xy, string what)
            {
                if (xy is not { Length: 2 }) Fail($"'{what}' must be [x, y]");
                var cell = new GridPosition(xy![0], xy[1]);
                if (!map.InBounds(cell)) Fail($"'{what}' [{cell.X}, {cell.Y}] is off the map");
                return cell;
            }

            GridPosition? at = null;
            List<GridPosition>? path = null;
            int radius = 0;
            switch (shape)
            {
                case LeyShape.Point:
                    at = Cell(p.At, "at");
                    break;
                case LeyShape.Area:
                    at = Cell(p.At, "at");
                    if (p.Radius is not (>= 1 and <= MaxRadius)) Fail($"an \"area\" needs a 'radius' between 1 and {MaxRadius}");
                    radius = p.Radius!.Value;
                    break;
                case LeyShape.Line:
                    if (p.Path is not { Count: >= 2 }) Fail("a \"line\" needs a 'path' of at least two waypoints");
                    path = p.Path!.Select(xy => Cell(xy, "path")).ToList();
                    break;
            }
            if (shape != LeyShape.Area && p.Radius is not null) Fail("only an \"area\" takes a 'radius'");

            var spec = new LeyPointSpec(id, shape, p.Power!.Value, aspect, at, radius, path);
            if (LeyPoint.FromSpec(spec, map).Cells.Count == 0) Fail("covers no floor cell");
            specs.Add(spec);
        }
        return specs;
    }

    /// <summary>The Redis snapshot of a spec (as authored).</summary>
    public static LeyPointEntry ToEntry(LeyPointSpec s) => new(
        s.Id, s.Shape.ToString().ToLowerInvariant(), s.Power, s.Aspect,
        s.At is { } at ? new Position(at.X, at.Y) : null,
        s.Shape == LeyShape.Area ? s.Radius : null,
        s.Path?.Select(c => new Position(c.X, c.Y)).ToList());

    public static LeyPointSpec ToSpec(LeyPointEntry e) => new(
        e.Id, Enum.Parse<LeyShape>(e.Shape, ignoreCase: true), e.Power, e.Aspect,
        e.At is { } at ? new GridPosition(at.X, at.Y) : null,
        e.Radius ?? 0,
        e.Path?.Select(c => new GridPosition(c.X, c.Y)).ToList());

    public static LeyPointDto ToDto(LeyPointEntry e) => new(
        e.Id, e.Shape, e.Power, e.Aspect,
        e.At is { } at ? new PositionDto(at.X, at.Y) : null,
        e.Radius,
        e.Path?.Select(c => new PositionDto(c.X, c.Y)).ToList());

    /// <summary>The aspect table sent on every map (M15 (a)), so the client compiles overlaps from the server's list.</summary>
    public static AspectsDto Aspects() => new(
        RulesConfig.Aspects.ToList(),
        RulesConfig.OpposedAspects.Select(p => new List<string> { p.A, p.B }).ToList());
}

/// <summary>A ley point as written in a map file (SPRINT_3M M15).</summary>
public sealed class LeyPointFileDto
{
    public string? Id { get; set; }
    public string? Shape { get; set; }
    public int[]? At { get; set; }
    public int? Radius { get; set; }
    public List<int[]>? Path { get; set; }
    public int? Power { get; set; }
    public string? Aspect { get; set; }
}
