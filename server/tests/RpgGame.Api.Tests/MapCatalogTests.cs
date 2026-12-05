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
    public void ShippedMaps_SpawnsCanReachEachOther()
    {
        // Risks: spawn cells walled off from the other side would make a GM encounter unwinnable.
        foreach (var m in MapCatalog.FromAppDirectory().All)
            foreach (var party in m.PartySpawns)
                Assert.True(m.EnemySpawns.Any(e => Pathfinder.Path(m.Map, party, e) is not null),
                    $"{m.Id}: party spawn {party} can't reach any enemy spawn");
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
    [InlineData("""{ "id": "x", "name": "X", "terrain": [".....", ".#...", ".....", ".....", "....."], "spawns": { "party": [[1, 1]] } }""", "'spawns.party' cell [1, 1] is a wall")]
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
