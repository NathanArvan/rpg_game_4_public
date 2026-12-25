using Microsoft.EntityFrameworkCore;
using RpgGame.Api.Reports;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>Battle reports (H2.2b, SPRINT_H2_2B P1–P7): summed from the saved rounds, and cut to what each viewer may see.</summary>
public class BattleReportTests
{
    private static readonly Guid Hero = Guid.NewGuid(), Seen = Guid.NewGuid(), Sniper = Guid.NewGuid(), Ogre = Guid.NewGuid();

    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static EncounterCombatant Combatant(Guid id, string name, string type, string user, int order) => new()
    {
        Id = id, CharacterName = name, CombatantType = type, UserId = user, SortOrder = order, Profile = TestProfiles.Values(),
    };

    private static readonly List<EncounterCombatant> Combatants =
    [
        Combatant(Hero, "Mira", "player", "p1", 0), Combatant(Seen, "Goblin", "monster", "gm", 1),
        Combatant(Sniper, "Sniper", "monster", "gm", 2), Combatant(Ogre, "Ogre", "monster", "gm", 3),
    ];

    private static StoredRoundStats Round(int damage, params Guid[]? seen) => new(new()
    {
        [Hero.ToString()] = new() { StartHp = 20, EndHp = 20 - damage, MaxHp = 20, DamageTaken = damage },
        [Seen.ToString()] = new() { StartHp = 10, EndHp = 10, MaxHp = 10 },
        [Sniper.ToString()] = new()
        {
            DamageDealt = damage, AttacksRolled = 1, Hits = 1, CellsMoved = 3, ApAvailable = 4, D20Counts = [.. new int[14], 1, .. new int[5]],
            Actions = { ["twin_shot"] = new ActionStats { Uses = 1 } }, AttacksWasted = { [WastedReason.NoLineOfSight] = 1 },
        },
        [Ogre.ToString()] = new() { CellsMoved = 2 },
    }, seen?.Select(g => g.ToString()).ToList());

    [Fact]
    public void AFoggedReport_FoldsTheEnemiesThePartyNeverSaw_IntoOneRowThatGivesNothingAway()
    {
        var one = Round(4, []);
        var two = Round(6, Seen); // the goblin only came into view in round 2
        var totals = StoredRoundStats.Sum([one, two]);

        var (rows, rounds) = BattleReportView.For(Combatants, totals, [(1, one), (2, two)], "p1", isGm: false);

        Assert.Equal(["Mira", "Goblin", "Unseen enemies"], rows.Select(r => r.Name));
        Assert.Equal([true, false, false], rows.Select(r => r.IsMine));
        var unseen = rows[2];
        Assert.Equal((10, 2, 2, 15.0), (unseen.Stats.DamageDealt, unseen.Stats.AttacksRolled, unseen.Stats.Hits, unseen.Stats.D20Average));
        Assert.Equal((null, null, null), (unseen.MaxHp, unseen.Status, unseen.ProfileName));
        Assert.Empty(unseen.Stats.Actions);
        Assert.Empty(unseen.Stats.AttacksWasted);
        Assert.Equal((0, 0), (unseen.Stats.CellsMoved, unseen.Stats.ApAvailable));
        Assert.Equal([4, 6], rounds.Select(r => r.Combatants.Single(c => c.Id == BattleReportView.UnseenId).DamageDealt));
        Assert.DoesNotContain(rounds.SelectMany(r => r.Combatants), c => c.Id == Sniper.ToString() || c.Id == Ogre.ToString());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void TheGM_AndEveryoneWithFogOff_SeesAll(bool fogged, bool isGm)
    {
        var round = Round(4, fogged ? [] : null);
        var (rows, _) = BattleReportView.For(Combatants, StoredRoundStats.Sum([round]), [(1, round)], isGm ? "gm" : "p1", isGm);

        Assert.Equal(["Mira", "Goblin", "Sniper", "Ogre"], rows.Select(r => r.Name));
        Assert.Equal("no_line_of_sight", Assert.Single(rows[2].Stats.AttacksWasted).Reason);
        Assert.Equal(!isGm, rows[0].IsMine);
    }

    [Fact]
    public void StoredStats_SurviveTheRoundTripThroughJson()
    {
        var json = Round(4, Seen).ToJson();
        var back = StoredRoundStats.FromJson(json);

        Assert.Equal(json, back.ToJson());
        Assert.Equal(1, back.Combatants[Sniper.ToString()].AttacksWasted[WastedReason.NoLineOfSight]);
        Assert.Contains("\"NoLineOfSight\":1", json); // by name: reordering the enum mustn't change old reports
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 0)] // under way before H2.2b: its first rounds were never counted
    [InlineData(null, 0)] // abandoned before a round resolved
    public async Task TheReport_NeedsTheBattlesFirstRound(int? firstRound, int expectedRounds)
    {
        await using var db = CreateDb();
        var id = Guid.NewGuid();
        if (firstRound is { } first)
            for (int i = 0; i < 2; i++)
                db.EncounterRoundStats.Add(new EncounterRoundStats { EncounterId = id, RoundNumber = first + i, Stats = Round(4, null).ToJson() });
        await db.SaveChangesAsync();

        await BattleReportWriter.AddAsync(db, id, "party");
        await db.SaveChangesAsync();

        var report = await db.BattleReports.SingleOrDefaultAsync();
        Assert.Equal(expectedRounds, report?.Rounds ?? 0);
        if (report is not null)
            Assert.Equal(8, StoredRoundStats.FromJson(report.Totals).Combatants[Hero.ToString()].DamageTaken);
    }

    [Fact]
    public void TheSetupHash_IgnoresNamesAndIds_AndChangesWithTheNumbers()
    {
        static string Hash(string name, int hp, int x, Action<CombatProfileValues>? retune = null, bool staminaRules = false)
        {
            var c = Combatant(Guid.NewGuid(), name, "player", "u" + name, 0);
            retune?.Invoke(c.Profile!);
            var state = new CombatantState(c.Id.ToString(), name, hp, CombatProfile.Default, new GridPosition(x, 1));
            return SetupHash.Of(new Encounter { Combatants = [c] }, new EncounterState(20, 20, [state]), staminaRules);
        }

        var hash = Hash("Mira", 20, 1);
        Assert.Equal(hash, Hash("Bram", 20, 1));
        Assert.NotEqual(hash, Hash("Mira", 19, 1));
        Assert.NotEqual(hash, Hash("Mira", 20, 2));
        Assert.NotEqual(hash, Hash("Mira", 20, 1, p => p.Dodge++));

        // Stamina values (SPRINT_STAMINA_PROTOTYPE P3) count only when the battle uses them.
        static void Stamina(CombatProfileValues p) => p.Stamina = new StaminaValues { Max = 12, Defence = 14 };
        Assert.Equal(hash, Hash("Mira", 20, 1, Stamina));
        var played = Hash("Mira", 20, 1, Stamina, staminaRules: true);
        Assert.NotEqual(hash, played);
        Assert.NotEqual(played, Hash("Mira", 20, 1, p => { Stamina(p); p.Stamina!.Max++; }, staminaRules: true));
    }
}
