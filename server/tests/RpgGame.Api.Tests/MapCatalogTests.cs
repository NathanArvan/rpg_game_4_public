using RpgGame.Api.Maps;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

public class MapCatalogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("maps-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string file, string json) => File.WriteAllText(Path.Combine(_dir, file), json);

    private const string Rows = """["......", "..##..", "......", "......", "......"]""";

    [Fact]
    public void ShippedMaps_AllLoad_IncludingFarmstead()
    {
        var farmstead = MapCatalog.FromAppDirectory().Find("farmstead");
        Assert.NotNull(farmstead);
        Assert.Equal((24, 20), (farmstead.Map.Width, farmstead.Map.Height));
        Assert.True(farmstead.Map.HasWalls);
        Assert.NotEmpty(farmstead.PartySpawns);
        Assert.NotEmpty(farmstead.EnemySpawns);
    }

    [Fact]
    public void Ruins_PillarHidesTheLookoutFromTheScout()
    {
        // 3M PR 3: the Ruins E2E test stands the Scout (14,15) and the Lookout (14,11) either side of the pillar (14,13).
        var ruins = MapCatalog.FromAppDirectory().Find("ruins");
        Assert.NotNull(ruins);
        Assert.True(ruins.Map.IsWall(new GridPosition(14, 13)));
        Assert.False(LineOfSight.Clear(ruins.Map, new GridPosition(14, 15), new GridPosition(14, 11)));
        // …while it sees the Bruiser (11,13), its nearest enemy, so the AI shoots from its post instead of moving.
        Assert.True(LineOfSight.Clear(ruins.Map, new GridPosition(11, 13), new GridPosition(14, 11)));
    }

    [Fact]
    public void FogPreset_EachCharacterSeesADifferentPartOfTheNightCamp()
    {
        // 3C PR 1: the Fog preset's E2E needs one enemy the party sees and one it doesn't. Vision: Skirmisher 8, Bruiser 6,
        // Scout 10 (on the rise at height 2: +2 over the ground).
        var camp = MapCatalog.FromAppDirectory().Find("night-camp")!.Map;
        GridPosition skirmisher = new(15, 13), scout = new(21, 13), bruiser = new(8, 15);
        bool PartySees(GridPosition enemy) =>
            Vision.Sees(camp, skirmisher, 8, enemy) || Vision.Sees(camp, scout, 10, enemy) || Vision.Sees(camp, bruiser, 6, enemy);

        Assert.Equal(2, camp.HeightAt(scout));
        Assert.True(Vision.Sees(camp, skirmisher, 8, new GridPosition(15, 6)));  // Goblin Sentry, through the north gate
        Assert.True(Vision.Sees(camp, bruiser, 6, new GridPosition(2, 15)));     // Goblin Scout, through the west gate
        Assert.False(Vision.Sees(camp, skirmisher, 8, new GridPosition(2, 15)));
        Assert.False(PartySees(new GridPosition(3, 2)));   // Goblin Lurker, in the west woods
        Assert.False(PartySees(new GridPosition(25, 3)));  // Goblin Archer: in the Scout's range from the rise, behind the wall
        Assert.False(PartySees(new GridPosition(17, 2)));  // Ogre
        // 3C PR 2: the Goblin Sniper (vision 12) sees the Bruiser from outside everyone's sight: "An unseen enemy hits Bruiser".
        Assert.False(PartySees(new GridPosition(0, 14)));
        Assert.True(Vision.Sees(camp, new GridPosition(0, 14), 12, bruiser));
    }

    [Fact]
    public void ShippedMaps_SpawnsCanReachEachOther()
    {
        // Risks: spawn cells walled off from the other side would make a GM encounter unwinnable.
        foreach (var m in MapCatalog.FromAppDirectory().All)
            foreach (var party in m.PartySpawns)
                Assert.True(m.EnemySpawns.Any(e => Pathfinder.Path(m.Map, party, e) is not null),
                    $"{m.Id}: party spawn {party} can't reach any enemy spawn");
    }

    [Fact]
    public void Wellspring_CompilesItsLeyPoints_WithBothOverlaps()
    {
        // 3M.5 (SPRINT_3M M19): the grove (life 2) meets the stream (water 1, not opposed: both stay) and the barrow
        // (death 1, opposed: life, the stronger, wins).
        var map = MapCatalog.FromAppDirectory().Find("wellspring")!.Map;
        Assert.Equal((24, 18), (map.Width, map.Height));
        Assert.Equal(new LeyCell(3, []), map.LeyAt(new GridPosition(12, 9)));
        Assert.Equal(new LeyCell(2, [new LeyAspect("flame", 2)]), map.LeyAt(new GridPosition(18, 4)));
        Assert.Equal(new LeyCell(2, [new LeyAspect("life", 2), new LeyAspect("water", 1)]), map.LeyAt(new GridPosition(5, 13)));
        Assert.Equal(new LeyCell(2, [new LeyAspect("life", 2), new LeyAspect("water", 1)]), map.LeyAt(new GridPosition(6, 13)));
        Assert.Equal(new LeyCell(2, [new LeyAspect("life", 2)]), map.LeyAt(new GridPosition(6, 12)));
        Assert.Equal(new LeyCell(1, [new LeyAspect("death", 1)]), map.LeyAt(new GridPosition(6, 10)));
        Assert.Null(map.LeyAt(new GridPosition(0, 0)));
    }

    [Fact]
    public void LeyPointsPreset_ShamanTakesTheForge_FirestarterShootsFromIt()
    {
        // 3M PR 4 "done when": the goblin Shaman takes the forge when it's free (ley tie-break, M23), and the Firestarter,
        // standing on it with the Bruiser in Firebolt's range, fires from there.
        var catalog = MapCatalog.FromAppDirectory();
        var preset = RpgGame.Api.QuickBattle.BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog, catalog)
            .All.Single(p => p.Id == "ley-points");
        var map = catalog.Find("wellspring")!.Map;
        var combatants = preset.Combatants.Select(c => new CombatantState(
            c.Name, c.Name, c.Profile.MaxHp,
            RpgGame.Api.CombatProfiles.CombatProfileMapping.ToRules(c.Profile, c.Side == "party" ? "player" : "monster"),
            new GridPosition(c.X, c.Y)) { Team = c.Side }).ToList();
        var ai = preset.Combatants.Where(c => c.Side == "enemy").Select(c => c.Name).ToList();
        var plans = EnemyAi.PlanRound(new EncounterState(map, combatants), new Dictionary<string, string>(), ai);

        var shamanMove = plans["Shaman"].Single(a => a.Type == ActionType.Move).TargetCell!.Value;
        Assert.NotNull(map.LeyAt(shamanMove));
        Assert.Contains("flame", map.LeyAt(shamanMove)!.Aspects.Select(a => a.Name));
        Assert.Equal(PlannedAction.Ability("firebolt", "Bruiser"), plans["Firestarter"][0]);
        Assert.DoesNotContain(plans["Firestarter"], a => a.Type == ActionType.Move);
    }

    [Theory]
    [InlineData("""{ "id": "", "shape": "point", "at": [0, 0], "power": 1 }""", "'id' is required")]
    [InlineData("""{ "id": "a", "shape": "blob", "at": [0, 0], "power": 1 }""", "'shape' must be")]
    [InlineData("""{ "id": "a", "shape": "point", "at": [0, 0], "power": 4 }""", "'power' must be between 1 and 3")]
    [InlineData("""{ "id": "a", "shape": "point", "at": [0, 0], "power": 1, "aspect": "shadow" }""", "'shadow' isn't an aspect")]
    [InlineData("""{ "id": "a", "shape": "point", "at": [9, 0], "power": 1 }""", "off the map")]
    [InlineData("""{ "id": "a", "shape": "point", "at": [2, 1], "power": 1 }""", "covers no floor cell")]
    [InlineData("""{ "id": "a", "shape": "area", "at": [0, 0], "power": 1 }""", "needs a 'radius' between 1 and 3")]
    [InlineData("""{ "id": "a", "shape": "area", "at": [0, 0], "radius": 4, "power": 1 }""", "needs a 'radius' between 1 and 3")]
    [InlineData("""{ "id": "a", "shape": "point", "at": [0, 0], "radius": 1, "power": 1 }""", "only an \"area\" takes a 'radius'")]
    [InlineData("""{ "id": "a", "shape": "line", "path": [[0, 0]], "power": 1 }""", "at least two waypoints")]
    [InlineData("""{ "id": "a", "shape": "point", "power": 1 }""", "'at' must be [x, y]")]
    public void BrokenLeyPoint_FailsNamingTheFileAndLeyPoint(string leyPoint, string expected)
    {
        Write("broken.json", $$"""{ "id": "x", "name": "X", "terrain": {{Rows}}, "leyPoints": [ {{leyPoint}} ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => new MapCatalog(_dir));
        Assert.Contains("broken.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void LeyPoints_MayOverlap_ButNotShareAnId()
    {
        Write("ok.json", $$"""
            { "id": "ok", "name": "Ok", "terrain": {{Rows}}, "leyPoints": [
              { "id": "a", "shape": "area", "at": [1, 1], "radius": 1, "power": 1, "aspect": "life" },
              { "id": "b", "shape": "line", "path": [[0, 0], [5, 0]], "power": 2, "aspect": "death" } ] }
            """);
        var map = Assert.Single(new MapCatalog(_dir).All).Map;
        Assert.Equal(new LeyCell(2, [new LeyAspect("death", 2)]), map.LeyAt(new GridPosition(1, 0)));
        Assert.Equal(["a", "b"], map.LeySpecs.Select(s => s.Id));

        Write("ok.json", $$"""
            { "id": "ok", "name": "Ok", "terrain": {{Rows}}, "leyPoints": [
              { "id": "a", "shape": "point", "at": [0, 0], "power": 1 }, { "id": "a", "shape": "point", "at": [1, 0], "power": 1 } ] }
            """);
        Assert.Contains("two ley points use this id", Assert.Throws<InvalidDataException>(() => new MapCatalog(_dir)).Message);
    }

    [Fact]
    public void Marsh_ShoreCellsForTheE2E()
    {
        // 3M PR 5: the Marsh E2E test stands the Bruiser (move 4) at (3,14): two cells into the water is in reach, three
        // aren't, and four dry cells north are.
        var map = MapCatalog.FromAppDirectory().Find("marsh")!.Map;
        var reach = Pathfinder.Reachable(map, new GridPosition(3, 14), 4);
        Assert.Equal(TerrainType.ShallowWater, map.TerrainAt(new GridPosition(4, 14)));
        Assert.True(reach.ContainsKey(new GridPosition(5, 14)));
        Assert.False(reach.ContainsKey(new GridPosition(6, 14)));
        Assert.True(reach.ContainsKey(new GridPosition(2, 10)));
        // The deep pool blocks movement but not sight; the bridge crosses it.
        Assert.True(map.BlocksMovement(new GridPosition(13, 9)));
        Assert.True(map.IsPassable(new GridPosition(15, 9)));
        Assert.True(LineOfSight.Clear(map, new GridPosition(11, 9), new GridPosition(20, 9)));
    }

    [Fact]
    public void HillFort_HeightsForTheE2E_TheCliffAndTheWayUp()
    {
        // 3M PR 6 (SPRINT_3M M21): the Hill Fort E2E test has the Bruiser on the knoll (4,15) hit the Sentry (5,15) one level
        // below: in melee reach, with the high-ground bonus.
        var map = MapCatalog.FromAppDirectory().Find("hill-fort")!.Map;
        Assert.Equal((28, 20), (map.Width, map.Height));
        Assert.True(map.HasHeights);
        GridPosition P(int x, int y) => new(x, y);
        Assert.True(Elevation.InMeleeReach(map, P(4, 15), P(5, 15), 1));
        Assert.Equal(2, Elevation.Accuracy(map, P(4, 15), P(5, 15)));
        // The west face is a cliff: no melee across it, no climbing it.
        Assert.Equal(EdgeKind.Cliff, Elevation.Edge(map, P(13, 8), P(14, 8)));
        Assert.False(Elevation.InMeleeReach(map, P(13, 8), P(14, 8), 1));
        Assert.False(Pathfinder.CanStep(map, P(13, 8), P(14, 8)));
        // The lookout tower stands a level above the plateau; the way up is by the slope ring, a level at a time.
        Assert.Equal(3, map.HeightAt(P(20, 6)));
        var path = Pathfinder.Path(map, P(4, 15), P(18, 9))!;
        Assert.Contains(path, c => map.HeightAt(c) == 1);
        Assert.All(path.Zip(path.Skip(1)), s => Assert.NotEqual(EdgeKind.Cliff, Elevation.Edge(map, s.First, s.Second)));
        // The ridge (x = 9) hides the field beyond it from anyone below it, not from the plateau.
        Assert.False(LineOfSight.Clear(map, P(7, 14), P(11, 14)));
        Assert.True(LineOfSight.Clear(map, P(15, 12), P(7, 14)));
    }

    [Fact]
    public void HillFortPreset_SentryStaysToFightTheBruiser()
    {
        // 3M PR 6 E2E: the Sentry's nearest enemy must be the Bruiser on the knoll, so it stays put and swings at it (if it
        // walked off toward someone else, the Bruiser's planned melee would be wasted).
        var catalog = MapCatalog.FromAppDirectory();
        var preset = RpgGame.Api.QuickBattle.BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog, catalog)
            .All.Single(p => p.Id == "hill-fort");
        var map = catalog.Find("hill-fort")!.Map;
        var combatants = preset.Combatants.Select(c => new CombatantState(
            c.Name, c.Name, c.Profile.MaxHp,
            RpgGame.Api.CombatProfiles.CombatProfileMapping.ToRules(c.Profile, c.Side == "party" ? "player" : "monster"),
            new GridPosition(c.X, c.Y)) { Team = c.Side }).ToList();
        var plans = EnemyAi.PlanRound(new EncounterState(map, combatants), new Dictionary<string, string>(), ["Sentry"]);
        Assert.Equal(PlannedAction.Melee("Bruiser"), plans["Sentry"][0]);
        Assert.DoesNotContain(plans["Sentry"], a => a.Type is ActionType.Move or ActionType.Disengage);
    }

    [Fact]
    public void Heights_Load_AndBrokenHeightsFailNamingTheCell()
    {
        // 3M PR 6 (SPRINT_3M M21): optional 'heights' rows, the terrain's size, one digit per cell.
        Write("hill.json", $$"""{ "id": "hill", "name": "Hill", "terrain": {{Rows}}, "heights": ["000000", "000000", "001200", "000000", "000009"] }""");
        var map = Assert.Single(new MapCatalog(_dir).All).Map;
        Assert.Equal(2, map.HeightAt(new GridPosition(3, 2)));
        Assert.Equal(9, map.HeightAt(new GridPosition(5, 4)));

        Write("hill.json", $$"""{ "id": "hill", "name": "Hill", "terrain": {{Rows}}, "heights": ["000000", "000000", "00a000", "000000", "000000"] }""");
        var ex = Assert.Throws<InvalidDataException>(() => new MapCatalog(_dir));
        Assert.Contains("hill.json", ex.Message);
        Assert.Contains("'heights' row 2, column 2", ex.Message);

        Write("hill.json", $$"""{ "id": "hill", "name": "Hill", "terrain": {{Rows}}, "heights": ["000000"] }""");
        Assert.Contains("'heights' has 1 rows", Assert.Throws<InvalidDataException>(() => new MapCatalog(_dir)).Message);
    }

    [Fact]
    public void TerrainCodes_Load()
    {
        // 3M PR 5 (SPRINT_3M M20): every code in the terrain table is accepted.
        Write("bog.json", """{ "id": "bog", "name": "Bog", "terrain": [".#,~T", "=x...", ".....", ".....", "....."] }""");
        var map = Assert.Single(new MapCatalog(_dir).All).Map;
        Assert.Equal(
            ["Floor", "Wall", "Rough ground", "Shallow water", "Thicket", "Deep water", "Chasm"],
            new[] { (0, 0), (1, 0), (2, 0), (3, 0), (4, 0), (0, 1), (1, 1) }.Select(c => map.TerrainAt(new GridPosition(c.Item1, c.Item2)).Name));
    }

    [Fact]
    public void ValidMap_Loads()
    {
        Write("yard.json", $$"""{ "id": "yard", "name": "Yard", "terrain": {{Rows}}, "spawns": { "party": [[0, 0]], "enemy": [[5, 4]] } }""");
        var map = Assert.Single(new MapCatalog(_dir).All);
        Assert.Equal(("yard", 6, 5), (map.Id, map.Map.Width, map.Map.Height));
        Assert.True(map.Map.IsWall(new GridPosition(2, 1)));
        Assert.Equal([new GridPosition(0, 0)], map.PartySpawns);
    }

    [Theory]
    [InlineData("""{ "name": "X", "terrain": ["....."] }""", "'id' is required")]
    [InlineData("""{ "id": "x", "name": "X", "terrain": ["....", "...."] }""", "between 5 and 60")]
    [InlineData("""{ "id": "x", "name": "X", "terrain": [".....", ".....", "..?..", ".....", "....."] }""", "row 2, column 2")]
    [InlineData("""{ "id": "x", "name": "X", "terrain": [".....", "....", ".....", ".....", "....."] }""", "row 1 is 4 cells long")]
    [InlineData("""{ "id": "x", "name": "X", "terrain": [".....", ".#...", ".....", ".....", "....."], "spawns": { "party": [[1, 1]] } }""", "'spawns.party' cell [1, 1] can't be stood on (Wall)")]
    [InlineData("""{ "id": "x", "name": "X", "terrain": [".....", ".=...", ".....", ".....", "....."], "spawns": { "party": [[1, 1]] } }""", "'spawns.party' cell [1, 1] can't be stood on (Deep water)")]
    [InlineData("""{ "id": "x", "name": "X", "terrain": [".....", ".....", ".....", ".....", "....."], "spawns": { "party": [[0, 0]], "enemy": [[0, 0]] } }""", "listed twice")]
    public void BrokenMap_FailsNamingTheFile(string json, string expected)
    {
        Write("broken.json", json);
        var ex = Assert.Throws<InvalidDataException>(() => new MapCatalog(_dir));
        Assert.Contains("broken.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void DuplicateIds_Fail()
    {
        Write("a.json", $$"""{ "id": "same", "name": "A", "terrain": {{Rows}} }""");
        Write("b.json", $$"""{ "id": "same", "name": "B", "terrain": {{Rows}} }""");
        Assert.Contains("same", Assert.Throws<InvalidDataException>(() => new MapCatalog(_dir)).Message);
    }
}
