using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>The stamina rules mode (docs/roadmap/SPRINT_STAMINA_PROTOTYPE.md): what the scenarios don't cover.</summary>
public class StaminaTests
{
    private static readonly RulesConfig On = RulesConfig.Default with { Stamina = StaminaRules.Default };
    private static readonly StaminaProfile Dodger = new(12, 15);

    private static CombatantState Fighter(string id, string team, int x, StaminaProfile? stamina, int hp = 20, bool downs = false) =>
        new(id, id, hp, new CombatProfile(20, 6, 10, 0, 0, 10, DamageDie.D6, CanBeDowned: downs) { Stamina = stamina }, new GridPosition(x, 5)) { Team = team };

    private static EncounterState Duel(StaminaProfile? a, StaminaProfile? b) =>
        new(20, 20, [Fighter("A", "party", 5, a), Fighter("B", "enemy", 6, b)]);

    private static Dictionary<string, IReadOnlyList<PlannedAction>> Plans(params (string Id, PlannedAction[] Queue)[] plans) =>
        plans.ToDictionary(p => p.Id, p => (IReadOnlyList<PlannedAction>)p.Queue);

    [Fact]
    public void SwitchedOff_StaminaValuesChangeNothing()
    {
        var plans = Plans(("A", [PlannedAction.Melee("B"), PlannedAction.Melee("B")]), ("B", [PlannedAction.Defend()]));
        var with = RoundResolver.Resolve(Duel(Dodger, Dodger), plans, new ScriptedDice(13, 4, 9));
        var without = RoundResolver.Resolve(Duel(null, null), plans, new ScriptedDice(13, 4, 9));

        Assert.Equal(without.Next.Combatants.Select(c => c.Hp), with.Next.Combatants.Select(c => c.Hp));
        Assert.All(with.Next.Combatants, c => Assert.Null(c.Stamina));
        Assert.All(with.Ticks, t => Assert.Empty(t.Stamina));
        Assert.Empty(with.StaminaRecovered);
        Assert.Contains(with.Ticks[0].Effects, e => e.Type == EffectType.Defend);
    }

    [Fact]
    public void WithoutStaminaValues_ACombatantNeverTiresAndUsesItsDodge()
    {
        var plans = Plans(("A", [PlannedAction.Melee("B"), PlannedAction.Melee("B")]));
        var outcome = RoundResolver.Resolve(Duel(null, null), plans, new ScriptedDice(9, 10, 3), On);

        Assert.False(outcome.Ticks[0].Attacks[0].Hit);
        Assert.Equal(DefenceResult.None, outcome.Ticks[0].Attacks[0].Defended);
        Assert.True(outcome.Ticks[1].Attacks[0].Hit);
        Assert.Null(outcome.Next.Combatants[0].Stamina);
    }

    [Fact]
    public void Defend_IsRefusedInPlanningAndDoesNothingInTheResolver()
    {
        var a = Fighter("A", "party", 5, Dodger);
        var check = PlanValidator.Validate(a.Position, a.Profile, [PlannedAction.Defend()], 20, 20, On);
        Assert.Equal(PlanValidator.DefendNotUsed, check.Error);
        Assert.True(PlanValidator.Validate(a.Position, a.Profile, [], 20, 20, On).IsValid);

        var outcome = RoundResolver.Resolve(Duel(Dodger, Dodger), Plans(("A", [PlannedAction.Defend()])), new ScriptedDice(), On);
        Assert.Empty(outcome.Ticks[0].Conditions);
        Assert.Empty(outcome.Ticks[0].Effects);
    }

    [Fact]
    public void AnyoneHealedBackUp_HasHalfTheirStamina()
    {
        var mend = new AbilityDefinition("mend", "Mend", 2, 0, ["healing"], new Targeting(TargetKind.Combatant, TargetFilter.Ally, 3), [new HealEffect(DamageDie.D6)]);
        var healer = Fighter("H", "party", 5, Dodger);
        healer = healer with { Profile = healer.Profile with { Abilities = [mend] } };
        var down = Fighter("D", "party", 6, Dodger, hp: 0, downs: true) with { Status = CombatantStatus.Downed, BleedoutRoundsLeft = 2, Stamina = -3 };
        var outcome = RoundResolver.Resolve(new EncounterState(20, 20, [healer, down]),
            Plans(("H", [PlannedAction.Ability("mend", "D")])), new ScriptedDice(4), On);

        Assert.Equal(6, outcome.Next.Combatants[1].Stamina); // half, and nothing more until it has had a round
    }

    [Fact]
    public void AStagger_ProtectsUntilTheEndOfTheNextRound()
    {
        var state = Duel(Dodger with { Defence = 8 }, Dodger);
        state = state with { Combatants = [state.Combatants[0] with { Stamina = 1 }, state.Combatants[1]] };
        var attack = Plans(("B", [PlannedAction.Melee("A")]));

        var first = RoundResolver.Resolve(state, attack, new ScriptedDice(12, 1), On);
        Assert.True(first.Ticks[0].Stamina.Single(s => s.CombatantId == "A").Staggered);
        Assert.Equal(1, first.Next.Combatants[0].SteadyRounds);

        EncounterState Tired(EncounterState s) => s with { Combatants = [s.Combatants[0] with { Stamina = 1 }, s.Combatants[1]] };
        var second = RoundResolver.Resolve(Tired(first.Next), attack, new ScriptedDice(12, 1), On);
        Assert.False(second.Ticks[0].Stamina.Single(s => s.CombatantId == "A").Staggered);
        Assert.True(second.Ticks[0].Stamina.Single(s => s.CombatantId == "A").Winded);

        var third = RoundResolver.Resolve(Tired(second.Next), attack, new ScriptedDice(12, 1), On);
        Assert.True(third.Ticks[0].Stamina.Single(s => s.CombatantId == "A").Staggered);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 5)]
    public void WeaponAbilities_CostOneAndAHalfStaminaPerAp(int ap, int cost)
    {
        var ability = new AbilityDefinition("x", "X", ap, 0, ["melee"], new Targeting(TargetKind.Combatant, TargetFilter.Enemy, 1),
            [new AttackEffect(AttackKind.Melee, DamageSpec.Weapon)]);
        Assert.Equal(cost, StaminaMath.Cost(ability, StaminaRules.Default));
        Assert.Equal(0, StaminaMath.Cost(ability with { Tags = ["spell"] }, StaminaRules.Default));
        Assert.Equal(1, StaminaMath.Cost(ability with { Stamina = new AbilityStamina(Cost: 1) }, StaminaRules.Default));
    }
}
