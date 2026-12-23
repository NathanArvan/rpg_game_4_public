using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>
/// Always-on trait modifiers (H2.1, SPRINT_H2_1 T3, T4): derived conditions through <see cref="ConditionMath"/>, reported
/// apart from conditions and Channeling. Scenarios cover the feed-style lines (<c>Scenarios/trait-*.json</c>).
/// </summary>
public class TraitTests
{
    private static TraitModifier Trait(string name, Modifiers m) => new(name.ToLowerInvariant().Replace(' ', '_'), name, m);

    private static CombatProfile Profile(params TraitModifier[] traits) =>
        CombatProfile.Default with { AlwaysOn = traits };

    private static CombatantState C(string id, int x, string team, CombatProfile? profile = null, int hp = 20) =>
        new(id, id, hp, profile ?? CombatProfile.Default, new GridPosition(x, 0)) { Team = team };

    private static RoundOutcome Melee(CombatantState attacker, CombatantState target, params int[] dice)
    {
        var state = new EncounterState(10, 10, [attacker, target]);
        var plans = new Dictionary<string, IReadOnlyList<PlannedAction>> { [attacker.Id] = [PlannedAction.Melee(target.Id)] };
        return RoundResolver.Resolve(state, plans, new ScriptedDice(dice));
    }

    [Fact]
    public void NoTraits_NoConditions()
    {
        Assert.Empty(Traits.Conditions(CombatProfile.Default, 20));
    }

    [Fact]
    public void Conditions_OnePerTrait_NamedAfterIt_WithTheTraitId()
    {
        var list = Traits.Conditions(Profile(
            Trait("Last Stand", new Modifiers(DamageTaken: new DamageTakenModifier(Flat: -1))),
            Trait("Sentinel", new Modifiers(Accuracy: 1, AttackKind: AttackKindFilter.Melee))), 20);

        Assert.Equal(2, list.Count);
        Assert.All(list, c => Assert.Equal(Traits.ConditionId, c.Id));
        Assert.Equal(["Last Stand", "Sentinel"], list.Select(c => c.Definition.Name));
        Assert.All(list, c => Assert.False(c.Definition.Harmful));
    }

    [Fact]
    public void EachTraitKeepsItsOwnAttackKindFilter()
    {
        var list = Traits.Conditions(Profile(
            Trait("Melee Edge", new Modifiers(Accuracy: 1, AttackKind: AttackKindFilter.Melee)),
            Trait("Ranged Edge", new Modifiers(Accuracy: 2, AttackKind: AttackKindFilter.Ranged))), 20);

        Assert.Equal(1, ConditionMath.AccuracyBonus(list, AttackKind.Melee));
        Assert.Equal(2, ConditionMath.AccuracyBonus(list, AttackKind.Ranged));
    }

    [Fact]
    public void Label_IsTheNameForOne_TraitsForSeveral_NullForNone()
    {
        var list = Traits.Conditions(Profile(
            Trait("Steady", new Modifiers(Accuracy: 1)), Trait("Keen", new Modifiers(Accuracy: 1))), 20);

        Assert.Null(Traits.Label([]));
        Assert.Equal("Steady", Traits.Label(list.Take(1)));
        Assert.Equal("traits", Traits.Label(list));
    }

    [Fact]
    public void Attack_TraitAccuracyAndDodge_AreReportedApartFromConditions()
    {
        var attacker = C("A", 0, "a", Profile(Trait("Sentinel", new Modifiers(Accuracy: 2))));
        var target = C("B", 1, "b", Profile(Trait("Nimble", new Modifiers(Dodge: 1))));

        var attack = Melee(attacker, target, 9, 4).Ticks[0].Attacks[0];

        // d20 9 + 2 = 11 vs Dodge 10 + 1 = 11: a hit only thanks to the traits.
        Assert.True(attack.Hit);
        var roll = attack.Roll!;
        Assert.Equal(2, roll.TraitAccuracy);
        Assert.Equal(1, roll.TraitDodge);
        Assert.Equal(0, roll.ConditionAccuracy);
        Assert.Equal(0, roll.ConditionDodge);
        Assert.Equal("Sentinel", roll.TraitAccuracyName);
        Assert.Equal("Nimble", roll.TraitDodgeName);
    }

    [Fact]
    public void Attack_TraitDamage_SumsTheAttackersDealtAndTheTargetsTaken()
    {
        var attacker = C("A", 0, "a", Profile(Trait("Brutal", new Modifiers(DamageDealt: 2))));
        var target = C("B", 1, "b", Profile(Trait("Last Stand", new Modifiers(DamageTaken: new DamageTakenModifier(Flat: -1)))));

        var attack = Melee(attacker, target, 15, 5).Ticks[0].Attacks[0];

        Assert.Equal(6, attack.Damage); // 5 + 2 - 1
        Assert.Equal(1, attack.TraitDamage);
        Assert.Equal(0, attack.ConditionDamage);
        Assert.Equal("traits", attack.TraitDamageName);
    }

    [Fact]
    public void Attack_NoTraits_ReportsNothing()
    {
        var attack = Melee(C("A", 0, "a"), C("B", 1, "b"), 15, 5).Ticks[0].Attacks[0];

        Assert.Equal(0, attack.TraitDamage);
        Assert.Null(attack.TraitDamageName);
        Assert.Equal(0, attack.Roll!.TraitAccuracy);
        Assert.Null(attack.Roll.TraitAccuracyName);
    }

    [Fact]
    public void Traits_SurviveFalling_AndAreNeverStoredAsConditions()
    {
        var target = C("B", 1, "b", Profile(Trait("Last Stand", new Modifiers(DamageTaken: new DamageTakenModifier(Flat: -1)))), hp: 3);
        var outcome = Melee(C("A", 0, "a"), target, 15, 8);

        var after = outcome.Next.Combatants.Single(c => c.Id == "B");
        Assert.Empty(after.Conditions);
        Assert.Single(after.Profile.AlwaysOn);
        Assert.Single(Traits.Conditions(after.Profile, after.Hp));
    }

    [Fact]
    public void Periodic_DamageGoesThroughTheBearersTraits()
    {
        var burning = new ActiveCondition(new ConditionDefinition("burning", "Burning", true, ["flame"],
            new Modifiers(Periodic: new PeriodicEffect(PeriodicKind.Damage, null, 3))), 1);
        var bearer = C("B", 1, "b", Profile(Trait("Last Stand", new Modifiers(DamageTaken: new DamageTakenModifier(Flat: -1)))))
            with { Conditions = [burning] };
        var state = new EncounterState(10, 10, [bearer]);

        var outcome = RoundResolver.Resolve(state, new Dictionary<string, IReadOnlyList<PlannedAction>>(), new ScriptedDice());

        Assert.Equal(2, outcome.PeriodicEffects.Single().Amount);
        Assert.Equal(18, outcome.Next.Combatants.Single().Hp);
    }

    [Fact]
    public void BelowHalfHpGate_OpensBelowHalf_NotAtHalf() // SPRINT_H2_1 T3 (Bloodlust)
    {
        var bloodlust = new TraitModifier("bloodlust", "Bloodlust", new Modifiers(DamageDealt: 2, AttackKind: AttackKindFilter.Melee),
            TraitGate.BelowHalfHp);
        var profile = CombatProfile.Default with { AlwaysOn = [bloodlust] }; // 20 max HP
        Assert.Empty(Traits.Conditions(profile, 10));
        Assert.Single(Traits.Conditions(profile, 9));
        Assert.Single(Traits.Conditions(profile, 0));
    }

    [Fact]
    public void ApCostOverride_ChangesOnlyItsActionType() // SPRINT_H2_1 T6 (Field Medic)
    {
        var config = RulesConfig.Default;
        var medic = CombatProfile.Default with { ApCostOverrides = new Dictionary<ActionType, int> { [ActionType.Stabilize] = 1 } };
        Assert.Equal(1, config.ApCost(PlannedAction.Stabilize("x"), medic));
        Assert.Equal(2, config.ApCost(PlannedAction.Stabilize("x"), CombatProfile.Default));
        Assert.Equal(config.MeleeApCost, config.ApCost(PlannedAction.Melee("x"), medic));
        Assert.NotEqual(medic, CombatProfile.Default); // the overrides are part of the profile's value
    }
}
