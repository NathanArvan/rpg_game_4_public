using System.Text.Json;
using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>
/// Ley points (SPRINT_3M M15–M17). <see cref="SharedCase"/> runs <c>contracts/ley-field-cases.json</c>, which the client's
/// <c>ley-field-cases.spec.ts</c> runs too; the rest pin Channeling's maths.
/// </summary>
public class LeyFieldTests
{
    private static readonly Lazy<CaseFile> SharedCases = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ley-field-cases.json");
        return JsonSerializer.Deserialize<CaseFile>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("ley-field-cases.json is empty");
    });

    public static IEnumerable<object[]> SharedCaseNames() => SharedCases.Value.Cases.Select(c => new object[] { c.Name });

    [Theory]
    [MemberData(nameof(SharedCaseNames))]
    public void SharedCase(string name)
    {
        var c = SharedCases.Value.Cases.Single(x => x.Name == name);
        var map = (c.Terrain is { } rows ? BattleMap.Parse(rows) : BattleMap.Open(c.Grid![0], c.Grid[1]))
            .WithLeyPoints(c.LeyPoints.Select(ToSpec).ToList());

        var actual = new List<string>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                if (map.LeyAt(new GridPosition(x, y)) is { } cell)
                    actual.Add(Describe(x, y, cell.Power, cell.Aspects.Select(a => (a.Name, a.Power))));
        var expected = c.Cells.Select(e => Describe(e.At[0], e.At[1], e.Power,
            e.Aspects.Select(a => (a[0].GetString()!, a[1].GetInt32())))).ToList();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SharedCases_HaveUniqueNames() =>
        Assert.Equal(SharedCases.Value.Cases.Count, SharedCases.Value.Cases.Select(c => c.Name).Distinct().Count());

    [Fact]
    public void PowerFor_MatchingAspect_CountsOneHigher_UpToFour()
    {
        var cell = new LeyCell(3, [new LeyAspect("flame", 3), new LeyAspect("life", 1)]);
        var flame = Ability("bolt", "flame");
        var life = Ability("mend", "life");
        Assert.Equal(3, Channeling.PowerFor(cell, null)); // basic attacks and defence: the cell's power
        Assert.Equal(4, Channeling.PowerFor(cell, flame)); // 3 + 1
        Assert.Equal(3, Channeling.PowerFor(cell, life)); // max(3, 1 + 1)
        Assert.Equal(4, Channeling.PowerFor(new LeyCell(3, [new LeyAspect("flame", 3)]) with { Power = 3 }, flame));
    }

    [Fact]
    public void PowerBonus_AddsWhileChanneling_CappedAtFour() // SPRINT_H2_1 T7 (Ley-Touched)
    {
        var touched = CombatProfile.Default with { ChannelingPowerBonus = 1 };
        var cell = new LeyCell(2, [new LeyAspect("flame", 3)]);
        Assert.Equal(3, Channeling.PowerFor(cell, null, touched));                    // 2 + 1
        Assert.Equal(4, Channeling.PowerFor(cell, Ability("bolt", "flame"), touched)); // 4 already: capped
        Assert.Equal(4, Channeling.WithBonus(3, CombatProfile.Default with { ChannelingPowerBonus = 2 }));
        Assert.Equal(0, Channeling.WithBonus(0, touched));                            // off a ley cell: nothing
        Assert.Equal(2, Channeling.PowerFor(cell, null, CombatProfile.Default));      // no bonus
    }

    [Fact]
    public void PowerBonus_RaisesTheBudgetsToo()
    {
        var map = BattleMap.Open(5, 5).WithLeyPoints([new LeyPointSpec("road", LeyShape.Point, 1, At: new GridPosition(1, 1))]);
        var strider = new AffinityDefinition("strider", "Strider", "", new Modifiers(Movement: 1));
        var profile = CombatProfile.Default with { Affinities = [strider], ChannelingPowerBonus = 1 };
        Assert.Equal(8, ConditionMath.EffectiveMovementRange(profile, Channeling.WithBudget([], profile, new GridPosition(1, 1), map)));
    }

    [Fact]
    public void Conditions_OneEntryPerAffinity_ScaledByPower_NamedAfterAll()
    {
        var ravager = new AffinityDefinition("ravager", "Ravager", "", new Modifiers(DamageDealt: 1, AttackKind: AttackKindFilter.Melee));
        var marksman = new AffinityDefinition("marksman", "Marksman", "", new Modifiers(Accuracy: 1, AttackKind: AttackKindFilter.Ranged));
        var list = Channeling.Conditions([ravager, marksman], 2);
        Assert.Equal(2, list.Count);
        Assert.All(list, c => Assert.Equal(Channeling.ConditionId, c.Id));
        Assert.All(list, c => Assert.Equal("Channeling: Ravager, Marksman", c.Definition.Name));
        Assert.Equal(2, ConditionMath.DamageDealtBonus(list, AttackKind.Melee));
        Assert.Equal(0, ConditionMath.DamageDealtBonus(list, AttackKind.Ranged)); // Ravager is melee damage only
        Assert.Equal(2, ConditionMath.AccuracyBonus(list, AttackKind.Ranged));
        Assert.Equal(0, ConditionMath.AccuracyBonus(list, AttackKind.Melee));
        Assert.Empty(Channeling.Conditions([ravager], 0));
        Assert.Empty(Channeling.Conditions([], 3));
    }

    [Fact]
    public void CooldownReduction_IsCappedAtTwo()
    {
        var adept = new AffinityDefinition("adept", "Adept", "", Modifiers.None, CooldownReduction: 1);
        Assert.Equal(1, Channeling.CooldownReduction([adept], 1));
        Assert.Equal(2, Channeling.CooldownReduction([adept], 3));
        Assert.Equal(0, Channeling.CooldownReduction([adept], 0));
    }

    [Fact]
    public void WithBudget_AddsChannelingOnlyOnALeyCellWhileStanding()
    {
        var strider = new AffinityDefinition("strider", "Strider", "", new Modifiers(Movement: 1));
        var map = BattleMap.Open(5, 5).WithLeyPoints([new LeyPointSpec("road", LeyShape.Point, 2, At: new GridPosition(1, 1))]);
        var profile = CombatProfile.Default with { Affinities = [strider] };
        var on = new CombatantState("R", "R", 20, profile, new GridPosition(1, 1));
        Assert.Equal(8, ConditionMath.EffectiveMovementRange(profile, Channeling.WithBudget(on, map)));
        Assert.Equal(6, ConditionMath.EffectiveMovementRange(profile, Channeling.WithBudget(on with { Position = new GridPosition(0, 0) }, map)));
        Assert.Equal(6, ConditionMath.EffectiveMovementRange(profile, Channeling.WithBudget(on with { Status = CombatantStatus.Downed }, map)));
    }

    [Fact]
    public void Map_WithLeyPoints_KeepsTheAuthoredShapes()
    {
        var spec = new LeyPointSpec("forge", LeyShape.Area, 2, "flame", new GridPosition(2, 2), 1);
        var map = BattleMap.Open(5, 5).WithLeyPoints([spec]);
        Assert.Equal([spec], map.LeySpecs);
        Assert.Equal(9, map.LeyPoints.Single().Cells.Count);
        Assert.True(map.HasLey);
        Assert.False(BattleMap.Open(5, 5).HasLey);
    }

    private static AbilityDefinition Ability(string id, string tag) =>
        new(id, id, 2, 0, [tag], new Targeting(TargetKind.Self, TargetFilter.Ally, 0), []);

    private static string Describe(int x, int y, int power, IEnumerable<(string Name, int Power)> aspects) =>
        $"({x},{y}) p{power} [{string.Join(", ", aspects.Select(a => $"{a.Name} {a.Power}"))}]";

    internal static LeyPointSpec ToSpec(LeyPointCase l) => new(
        l.Id,
        Enum.Parse<LeyShape>(l.Shape, ignoreCase: true),
        l.Power,
        l.Aspect,
        l.At is { } at ? new GridPosition(at[0], at[1]) : null,
        l.Radius ?? 0,
        l.Path?.Select(p => new GridPosition(p[0], p[1])).ToList());

    private sealed record CaseFile(List<Case> Cases);

    private sealed record Case(string Name, List<string>? Terrain, int[]? Grid, List<LeyPointCase> LeyPoints, List<CellCase> Cells);

    internal sealed record LeyPointCase(string Id, string Shape, int Power, string? Aspect, int[]? At, int? Radius, List<int[]>? Path);

    private sealed record CellCase(int[] At, int Power, List<JsonElement[]> Aspects);
}
