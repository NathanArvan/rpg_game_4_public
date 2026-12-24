using RpgGame.Api.Contracts.Battles;
using RpgGame.Api.Reports;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>Insights (H2.2b, SPRINT_H2_2B I1–I3): each rule at and just below its threshold, its words, and which three are shown.</summary>
public class BattleInsightsTests
{
    private static readonly EncounterCombatant Bram = new()
    {
        Id = Guid.NewGuid(), CharacterName = "Bram", CombatantType = "player", UserId = "p2", SortOrder = 1, Profile = TestProfiles.Values(),
    };

    /// <summary>The insights of "Mira", with these totals and abilities (by id, from the shipped catalog).</summary>
    private static List<BattleInsightDto> For(CombatantStats stats, string[]? abilities = null, params (bool MiraUp, bool BramFell)[] rounds)
    {
        var profile = TestProfiles.Values();
        profile.Abilities = (abilities ?? []).Select(id => TestProfiles.Catalog.Abilities.Find(id)!.Copy()).ToList();
        var mira = new EncounterCombatant { Id = Guid.NewGuid(), CharacterName = "Mira", CombatantType = "player", UserId = "p1", Profile = profile };
        var totals = new StoredRoundStats(new() { [mira.Id.ToString()] = stats, [Bram.Id.ToString()] = new() }, null);
        var played = rounds.Select((r, i) => (i + 1, new StoredRoundStats(new()
        {
            [mira.Id.ToString()] = new() { RoundsStanding = r.MiraUp ? 1 : 0 },
            [Bram.Id.ToString()] = new() { Falls = r.BramFell ? 1 : 0 },
        }, null))).ToList();
        return BattleInsights.For(mira, totals, [mira, Bram], played);
    }

    private static CombatantStats Used(string id, CombatantStats? stats = null)
    {
        stats ??= new();
        stats.Actions[id] = new ActionStats { Uses = 1, Rolled = 1 };
        return stats;
    }

    private static void One(string tone, string text, List<BattleInsightDto> insights)
    {
        var only = Assert.Single(insights);
        Assert.Equal((tone, text), (only.Tone, only.Text));
    }

    [Fact]
    public void AQuietBattle_HasNone() => Assert.Empty(For(new CombatantStats()));

    [Fact]
    public void WastedAttacks_From2_AndAQuarterOfThem()
    {
        static CombatantStats Stats(int rolled, int unseen, int far = 0)
        {
            var s = new CombatantStats { AttacksRolled = rolled, AttacksWasted = { [WastedReason.NoLineOfSight] = unseen } };
            if (far > 0) s.AttacksWasted[WastedReason.OutOfMeleeReach] = far;
            return s;
        }

        One("bad", "3 of 7 attacks were wasted: no line of sight.", For(Stats(4, 3)));
        One("bad", "3 of 5 attacks were wasted: 2 out of reach, 1 no line of sight.", For(Stats(2, 1, 2)));
        One("bad", "2 of 8 attacks were wasted: no line of sight.", For(Stats(6, 2)));
        Assert.Empty(For(Stats(7, 2)));
        Assert.Empty(For(Stats(1, 1)));

        var burst = Stats(4, 3);
        burst.Actions["ley_burst"] = new ActionStats { Uses = 1, Damage = 5 }; // can't miss: its attacks aren't counted
        One("bad", "3 attacks were wasted: no line of sight.", For(burst));
    }

    [Theory]
    [InlineData(18, 13, "Left 5 of 18 AP unspent.")]
    [InlineData(20, 16, "Left 4 of 20 AP unspent.")]
    [InlineData(21, 17, null)] // under a fifth
    [InlineData(6, 3, null)] // under 4
    public void UnspentAp_From4_AndAFifthOfIt(int available, int spent, string? expected)
    {
        var insights = For(new CombatantStats { ApAvailable = available, ApSpent = spent });
        if (expected is null) Assert.Empty(insights); else One("bad", expected, insights);
    }

    [Fact]
    public void AnUnusedHeal_NamesTheFirstAllyToFall_WhileTheHealerStood()
    {
        One("bad", "Never used Mend; Bram fell in round 2.", For(new(), ["mend"], (true, false), (true, true), (true, true)));
        Assert.Empty(For(new(), ["mend"], (true, false)));
        Assert.Empty(For(new(), ["mend"], (true, false), (false, true))); // the healer was down too
        Assert.Empty(For(Used("mend"), ["mend"], (true, true)));
        Assert.Empty(For(new(), ["second_wind"], (true, true))); // heals only its user
    }

    [Fact]
    public void UnusedAbilities_AreListedAfter4RoundsStanding()
    {
        One("neutral", "Never used Cleave in 4 rounds.", For(new() { RoundsStanding = 4 }, ["cleave"]));
        One("neutral", "Never used Cleave, Dash or Mend in 5 rounds.", For(new() { RoundsStanding = 5 }, ["cleave", "dash", "mend"]));
        Assert.Empty(For(new() { RoundsStanding = 3 }, ["cleave"]));
        Assert.Empty(For(Used("cleave", new() { RoundsStanding = 4 }), ["cleave"]));
    }

    [Theory]
    [InlineData(3, 14, "Provoked 3 opportunity attacks, for 14 damage.")]
    [InlineData(2, 1, "Provoked 2 opportunity attacks, for 1 damage.")]
    [InlineData(1, 9, null)]
    [InlineData(3, 0, null)]
    public void ProvokedAttacks_From2_ThatHurt(int provoked, int damage, string? expected)
    {
        var insights = For(new CombatantStats { OpportunityAttacksProvoked = provoked, OpportunityDamageTaken = damage, MaxHp = 20 });
        if (expected is null) Assert.Empty(insights); else One("bad", expected, insights);
    }

    [Fact]
    public void TheMostDecisiveModifier_From2Results()
    {
        static List<BattleInsightDto> Swings(params (string Name, SwingStats Stats)[] swings) =>
            For(new CombatantStats { Swings = swings.ToDictionary(s => s.Name, s => s.Stats) });

        One("good", "High ground turned 2 misses into hits.", Swings((BattleStats.HighGround, new() { HitsGained = 2 })));
        One("good", "Parry made 3 enemy attacks miss.",
            Swings((BattleStats.HighGround, new() { HitsGained = 2 }), (BattleStats.Reaction, new() { HitsAvoided = 3 })));
        One("bad", "Conditions turned 2 hits into misses.", Swings((BattleStats.ConditionsSwing, new() { HitsLost = 2, HitsGained = 1 })));
        One("bad", "Conditions let 2 enemy attacks hit.", Swings((BattleStats.ConditionsSwing, new() { HitsSuffered = 2 })));
        Assert.Empty(Swings((BattleStats.HighGround, new() { HitsGained = 1 }), (BattleStats.TraitsSwing, new() { HitsGained = 1 })));
    }

    [Theory]
    [InlineData(3, 0, "bad", "Overwatch never fired in 3 tries.")]
    [InlineData(3, 2, "good", "Overwatch fired 2 of 3 times.")]
    [InlineData(4, 2, null, null)]
    [InlineData(1, 0, null, null)]
    [InlineData(1, 1, null, null)]
    public void PreparedReactions_From2(int prepared, int fired, string? tone, string? expected)
    {
        var insights = For(Used("overwatch", new() { ReactionsPrepared = prepared, ReactionsFired = fired }), ["overwatch"]);
        if (expected is null) Assert.Empty(insights); else One(tone!, expected, insights);
    }

    [Fact]
    public void SeveralKindsOfPreparedReaction_AreNotNamed() =>
        One("bad", "Prepared reactions never fired in 2 tries.",
            For(Used("brace", Used("overwatch", new() { ReactionsPrepared = 2 })), ["overwatch", "brace"]));

    [Theory]
    [InlineData(7, 9, "9 of 16 healing went over max HP.")]
    [InlineData(8, 4, "4 of 12 healing went over max HP.")]
    [InlineData(9, 4, null)]
    [InlineData(0, 3, null)]
    public void Overheal_From4_AndAThirdOfIt(int healed, int over, string? expected)
    {
        var insights = For(new CombatantStats { HealingDone = healed, Overheal = over });
        if (expected is null) Assert.Empty(insights); else One("bad", expected, insights);
    }

    [Theory]
    [InlineData(12, 6, "6 of 18 damage was more than the targets had left.")]
    [InlineData(13, 6, null)]
    [InlineData(5, 5, null)]
    public void Overkill_From6_AndAThirdOfIt(int dealt, int over, string? expected)
    {
        var insights = For(new CombatantStats { DamageDealt = dealt, Overkill = over });
        if (expected is null) Assert.Empty(insights); else One("neutral", expected, insights);
    }

    [Theory]
    [InlineData(8, 3, 5.1, "Hit 3 of 8; 5.1 expected. The dice, not the plan.")]
    [InlineData(6, 6, 4.5, "Hit 6 of 6; 4.5 expected. The dice helped.")]
    [InlineData(8, 4, 5.4, null)] // under 1.5 off
    [InlineData(5, 0, 4.0, null)] // too few rolls
    public void Luck_From6Rolls_And1Point5HitsOff(int rolled, int hits, double expectedHits, string? expected)
    {
        var insights = For(new CombatantStats { AttacksRolled = rolled, Hits = hits, ExpectedHits = expectedHits });
        if (expected is null) Assert.Empty(insights); else One("neutral", expected, insights);
    }

    [Fact]
    public void TheThreeWeightiest_AreShown_TheMostTellingFirst()
    {
        var insights = For(new CombatantStats
        {
            AttacksRolled = 6, Hits = 4, ExpectedHits = 4, AttacksWasted = { [WastedReason.OutOfRange] = 6 }, // 70
            Swings = { [BattleStats.HighGround] = new() { HitsGained = 3 } }, // 60
            OpportunityAttacksProvoked = 2, OpportunityDamageTaken = 4, MaxHp = 20, // 52
            ApAvailable = 20, ApSpent = 14, // 48
            DamageDealt = 12, Overkill = 6, // 23
        });
        Assert.Equal(["wasted_attacks", "decisive_modifier", "provoked_attacks"], insights.Select(i => i.Rule));
    }

    [Fact]
    public void AReport_HasThemForTheWholeParty_AndNeverForEnemies()
    {
        var goblin = new EncounterCombatant { Id = Guid.NewGuid(), CharacterName = "Goblin", CombatantType = "monster", UserId = "gm", Profile = TestProfiles.Values() };
        static CombatantStats Idle() => new() { ApAvailable = 10 };
        var round = new StoredRoundStats(new() { [Bram.Id.ToString()] = Idle(), [goblin.Id.ToString()] = Idle() }, null);

        foreach (var (user, isGm) in new[] { ("someone else in the party", false), ("gm", true) })
        {
            var (rows, _) = BattleReportView.For([Bram, goblin], round, [(1, round)], user, isGm);
            Assert.Equal("Left 10 of 10 AP unspent.", Assert.Single(rows[0].Insights).Text);
            Assert.Empty(rows[1].Insights);
        }
    }
}
