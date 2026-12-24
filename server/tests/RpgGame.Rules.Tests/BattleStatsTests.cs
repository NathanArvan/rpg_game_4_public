using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>
/// What each battle report number means (SPRINT_H2_2B M3–M6), on rounds the real resolver played. That the numbers add up is
/// checked over every scenario too (<c>ScenarioTests.CheckStats</c>).
/// </summary>
public class BattleStatsTests
{
    private static CombatantState C(string id, string team, int x, int y, int hp = 20, params AbilityDefinition[] abilities) =>
        new(id, id, hp, new CombatProfile(20, 6, 10, 0, 0, 10, new DamageDie(8), 6) { Abilities = abilities }, new GridPosition(x, y),
            CombatantStatus.Standing)
        { Team = team };

    private static readonly AbilityDefinition Mend = new("mend", "Mend", 2, 0, [],
        new Targeting(TargetKind.Combatant, TargetFilter.Ally, 4), [new HealEffect(new DamageDie(8))]);

    private static readonly AbilityDefinition Overwatch = new("overwatch", "Overwatch", 2, 0, [],
        new Targeting(TargetKind.Trigger, TargetFilter.Enemy, 6), [new AttackEffect(AttackKind.Ranged, DamageSpec.Weapon)],
        Activation: AbilityActivation.Prepared)
    { Trigger = new ReactionTrigger(TriggerKind.EnemyMovesWithin, 6) };

    private static (Dictionary<string, CombatantStats> Stats, RoundOutcome Outcome) Play(
        EncounterState state, int[] dice, params (string Id, PlannedAction[] Queue)[] plans)
    {
        var scripted = new ScriptedDice(dice);
        var outcome = RoundResolver.Resolve(state, plans.ToDictionary(p => p.Id, p => (IReadOnlyList<PlannedAction>)p.Queue), scripted);
        Assert.Equal(0, scripted.Remaining);
        return (BattleStats.OfRound(state, outcome), outcome);
    }

    private static EncounterState State(params CombatantState[] combatants) => new(20, 20, combatants);

    [Fact]
    public void HitsMissesDiceAndDamage_AreCountedForBothSides()
    {
        // Dodge 10, +0: 12 hits for 5, 4 misses.
        var (s, _) = Play(State(C("A", "party", 5, 5), C("G", "enemy", 5, 6)), [12, 5, 4],
            ("A", [PlannedAction.Melee("G"), PlannedAction.Melee("G")]));

        Assert.Equal((2, 1, 5, 5), (s["A"].AttacksRolled, s["A"].Hits, s["A"].DamageDealt, s["A"].BiggestHit));
        Assert.Equal(1.1, s["A"].ExpectedHits, 6); // 55% twice
        Assert.Equal((1, 1), (s["A"].D20Counts[11], s["A"].D20Counts[3]));
        Assert.Equal((2, 1, 5), (s["G"].AttacksAgainst, s["G"].MissesAgainst, s["G"].DamageTaken));
        Assert.Equal((6, 4, 0), (s["A"].ApAvailable, s["A"].ApSpent, s["A"].ApWasted));
        var melee = s["A"].Actions[BattleStats.Melee];
        Assert.Equal((2, 2, 1, 5), (melee.Uses, melee.Rolled, melee.Hits, melee.Damage));
    }

    [Fact]
    public void AWastedAttack_IsNotAMiss()
    {
        var (s, _) = Play(State(C("A", "party", 5, 5), C("G", "enemy", 9, 9)), [], ("A", [PlannedAction.Melee("G")]));

        Assert.Equal((0, 0), (s["A"].AttacksRolled, s["G"].AttacksAgainst));
        Assert.Equal(1, s["A"].AttacksWasted[WastedReason.OutOfMeleeReach]);
        Assert.Equal(2, s["A"].ApWasted);
    }

    [Fact]
    public void DamagePastZero_IsOverkill_AndTheAttackThatReachedZeroGetsTheFall()
    {
        // G has 6 HP; A hits for 4, B for 7 in the same tick: 4 + 2 count, 5 is overkill.
        var (s, _) = Play(State(C("A", "party", 5, 5), C("B", "party", 6, 6), C("G", "enemy", 5, 6, hp: 6)), [15, 4, 15, 7],
            ("A", [PlannedAction.Melee("G")]), ("B", [PlannedAction.Melee("G")]));

        Assert.Equal((4, 0, 0), (s["A"].DamageDealt, s["A"].Overkill, s["A"].FallsCaused));
        Assert.Equal((2, 5, 1, 7), (s["B"].DamageDealt, s["B"].Overkill, s["B"].FallsCaused, s["B"].BiggestHit));
        Assert.Equal((6, 1, 0), (s["G"].DamageTaken, s["G"].Falls, s["G"].EndHp));
    }

    [Fact]
    public void HealingInTheSameTick_AbsorbsDamageFirst()
    {
        // B at 3 HP takes 7 and is mended 6: ends on 2, didn't fall, and nothing was wasted.
        var (s, _) = Play(State(C("A", "party", 5, 5, 20, Mend), C("B", "party", 5, 6, hp: 3), C("G", "enemy", 5, 7)), [6, 15, 7],
            ("A", [PlannedAction.Ability("mend", "B")]), ("G", [PlannedAction.Melee("B")]));

        Assert.Equal((6, 0), (s["A"].HealingDone, s["A"].Overheal));
        Assert.Equal((7, 0), (s["G"].DamageDealt, s["G"].Overkill));
        Assert.Equal((7, 6, 2, 0), (s["B"].DamageTaken, s["B"].HealingReceived, s["B"].EndHp, s["B"].Falls));
    }

    [Fact]
    public void HealingOverMaxHp_IsOverheal()
    {
        var (s, _) = Play(State(C("A", "party", 5, 5, 20, Mend), C("B", "party", 5, 6, hp: 18)), [5],
            ("A", [PlannedAction.Ability("mend", "B")]));

        Assert.Equal((2, 3), (s["A"].HealingDone, s["A"].Overheal));
        Assert.Equal((1, 2), (s["A"].Actions["mend"].Uses, s["A"].Actions["mend"].Healing));
    }

    [Fact]
    public void OpportunityAttacksAndPreparedReactions_CountAsAttacksAndOnTheirOwn()
    {
        // G leaves A's reach (12 hits for 3) under B's Overwatch (2 misses).
        var (s, _) = Play(State(C("A", "party", 5, 5), C("B", "party", 9, 5, 20, Overwatch), C("G", "enemy", 5, 6)), [12, 3, 2],
            ("B", [PlannedAction.Ability("overwatch")]), ("G", [PlannedAction.Move(5, 8)]));

        Assert.Equal((1, 3, 1, 3), (s["A"].OpportunityAttacksMade, s["A"].OpportunityDamageDealt, s["A"].Hits, s["A"].DamageDealt));
        Assert.Equal(3, s["A"].Actions[BattleStats.Opportunity].Damage);
        Assert.Equal((1, 3, 2), (s["G"].OpportunityAttacksProvoked, s["G"].OpportunityDamageTaken, s["G"].AttacksAgainst));
        Assert.Equal((1, 1, 1, 0), (s["B"].ReactionsPrepared, s["B"].ReactionsFired, s["B"].AttacksRolled, s["B"].Hits));
        Assert.Equal((1, 1), (s["B"].Actions["overwatch"].Uses, s["B"].Actions["overwatch"].Rolled));
        Assert.Equal(2, s["G"].CellsMoved);
    }

    [Theory]
    [InlineData("A", 4, 0)] // applied by an enemy: its damage
    [InlineData(null, 0, 0)] // by nobody
    [InlineData("H", 0, 4)] // by an ally: never "damage dealt"
    public void DamageOverTime_IsCreditedToWhoeverAppliedIt(string? source, int dealt, int toAllies)
    {
        var burning = new ConditionDefinition("burning", "Burning", true, ["flame"],
            new Modifiers(Periodic: new PeriodicEffect(PeriodicKind.Damage, null, 4)));
        var g = C("G", "enemy", 9, 9) with { Conditions = [new ActiveCondition(burning, 1, source)] };
        var (s, _) = Play(State(C("A", "party", 5, 5), C("H", "enemy", 1, 1), g), []);

        Assert.Equal(4, s["G"].DamageTaken);
        Assert.Equal((dealt, dealt), (s["A"].DamageDealt, s["A"].PeriodicDamage));
        Assert.Equal(toAllies, s["H"].DamageToAllies);
    }

    [Theory]
    [InlineData(8, 3, 1, 0)]  // 8 + 2 meets Dodge 10 only from above
    [InlineData(10, 3, 0, 0)] // hits anyway
    [InlineData(5, null, 0, 0)] // misses anyway
    public void ASwing_IsAResultTheModifierDecided(int d20, int? damage, int gained, int lost)
    {
        var rows = Enumerable.Range(0, 20).Select(y => new string(y == 5 ? '1' : '0', 20)).ToList();
        var state = new EncounterState(BattleMap.Open(20, 20).WithHeights(rows), [C("A", "party", 5, 5), C("G", "enemy", 5, 6)]);
        var (s, _) = Play(state, damage is { } d ? [d20, d] : [d20], ("A", [PlannedAction.Melee("G")]));

        var swing = s["A"].Swings.GetValueOrDefault(BattleStats.HighGround) ?? new SwingStats();
        Assert.Equal((gained, lost), (swing.HitsGained, swing.HitsLost));
    }

    [Fact]
    public void Defending_IsCreditedWithTheHitsItAvoided()
    {
        // Guarded +3: 11 misses Dodge 13 but would have hit 10.
        var (s, _) = Play(State(C("A", "party", 5, 5), C("G", "enemy", 5, 6)), [11],
            ("A", [PlannedAction.Melee("G")]), ("G", [PlannedAction.Defend()]));

        Assert.Equal(1, s["G"].Swings[BattleStats.ConditionsSwing].HitsAvoided);
        Assert.Empty(s["A"].Swings);
    }

    [Theory]
    [InlineData(0, 10, 0.55)]
    [InlineData(20, 10, 1.0)] // no natural 1
    [InlineData(0, 25, 0.0)]  // no natural 20
    public void HitChance_FollowsTheRollsNumbers(int accuracy, int dodge, double expected) =>
        Assert.Equal(expected, BattleStats.HitChance(new AttackRoll(1, accuracy, dodge)), 6);

    [Fact]
    public void Rounds_AddUp_KeepingTheFirstStartAndTheLastEnd()
    {
        var state = State(C("A", "party", 5, 5), C("G", "enemy", 5, 6));
        var (one, first) = Play(state, [12, 5], ("A", [PlannedAction.Melee("G")]));
        var (two, _) = Play(first.Next, [13, 8], ("A", [PlannedAction.Melee("G")]));

        var g = CombatantStats.Sum([one["G"], two["G"]]);
        Assert.Equal((20, 7, 13, 2), (g.StartHp, g.EndHp, g.DamageTaken, g.RoundsStanding));
        var a = CombatantStats.Sum([one["A"], two["A"]]);
        Assert.Equal((2, 8, 13, 2), (a.AttacksRolled, a.BiggestHit, a.Actions[BattleStats.Melee].Damage, a.D20Counts.Sum()));
        Assert.Equal(1, one["A"].AttacksRolled); // the rounds themselves are untouched
    }
}
