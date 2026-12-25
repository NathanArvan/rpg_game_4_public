using RpgGame.Rules;
using Xunit.Abstractions;

namespace RpgGame.Rules.Tests;

/// <summary>
/// Does pacing yourself pay (SPRINT_STAMINA_PROTOTYPE T9)? One hero surrounded by Grunts, everyone next to each other, basic
/// attacks only, on the real resolver. Seeded, so it gives the same numbers every run until a rule or a value changes.
/// </summary>
public class StaminaBalanceTests(ITestOutputHelper output)
{
    private const int Fights = 1000, MaxRounds = 60;

    private enum Policy { AllOut, Mix, Single }

    private static readonly StaminaRules Rules = StaminaRules.Default;
    private static readonly RulesConfig On = RulesConfig.Default with { Stamina = Rules };

    private static CombatProfile Vanguard => new(24, 4, 8, 1, -2, 10, DamageDie.D6)
        { Stamina = new(12, 15, DefenceKind.Block, BlockValue: 3, BlocksRanged: true, Poise: 1) };
    private static CombatProfile Reaver => new(22, 5, 9, 2, -2, 9, DamageDie.D8)
        { Stamina = new(12, 11, DefenceKind.Block, BlockValue: 2, Poise: 2, Armour: 1, Impact: 3) };
    private static CombatProfile Rogue => new(14, 7, 14, 2, 1, 13, DamageDie.D4) { Stamina = new(12, 15) };
    private static CombatProfile Grunt => new(10, 5, 10, 0, 0, 10, DamageDie.D4) { Stamina = new(8, 12) };

    [Fact]
    public void PacingYourself_BeatsBothExtremes()
    {
        (string Name, CombatProfile Hero, int Grunts)[] matchups =
            [("Vanguard v 2", Vanguard, 2), ("Vanguard v 3", Vanguard, 3), ("Reaver v 3", Reaver, 3), ("Rogue v 2", Rogue, 2)];

        int pays = 0;
        output.WriteLine("matchup        all-out   mix  single  today | rounds mix / today");
        foreach (var (name, hero, grunts) in matchups)
        {
            var allOut = Play(hero, grunts, Policy.AllOut, On);
            var mix = Play(hero, grunts, Policy.Mix, On);
            var single = Play(hero, grunts, Policy.Single, On);
            var today = Play(hero, grunts, Policy.AllOut, RulesConfig.Default);
            output.WriteLine($"{name,-13} {allOut.Wins,7:P0} {mix.Wins,6:P0} {single.Wins,6:P0} {today.Wins,6:P0} | {mix.Rounds:F1} / {today.Rounds:F1}");
            if (mix.Wins >= Math.Max(allOut.Wins, single.Wins) + 0.05) pays++;
        }
        Assert.True(pays >= 3, $"Mixing attacks and rest should win at least 5 points more often than either extreme in 3 of 4 matchups; it did in {pays}.");
    }

    private static (double Wins, double Rounds) Play(CombatProfile hero, int grunts, Policy policy, RulesConfig config)
    {
        int wins = 0, rounds = 0;
        Parallel.For(0, Fights, seed =>
        {
            var (won, took) = Fight(hero, grunts, policy, config, new SeededDice(seed));
            if (won) Interlocked.Increment(ref wins);
            Interlocked.Add(ref rounds, took);
        });
        return ((double)wins / Fights, (double)rounds / Fights);
    }

    private static (bool Won, int Rounds) Fight(CombatProfile hero, int grunts, Policy policy, RulesConfig config, IDiceRoller dice)
    {
        GridPosition[] around = [new(4, 5), new(6, 5), new(5, 4)];
        var state = new EncounterState(10, 10,
        [
            new CombatantState("hero", "Hero", hero.MaxHp, hero, new GridPosition(5, 5)) { Team = "party" },
            .. Enumerable.Range(0, grunts).Select(i => new CombatantState($"g{i}", $"Grunt {i}", Grunt.MaxHp, Grunt, around[i]) { Team = "enemy" }),
        ]);

        for (int round = 1; ; round++)
        {
            var target = state.Combatants.Skip(1).Where(c => !c.IsDefeated).MinBy(c => c.Hp)!;
            var plans = state.Combatants.Where(c => !c.IsDefeated).ToDictionary(c => c.Id, c => (IReadOnlyList<PlannedAction>)
                Enumerable.Repeat(PlannedAction.Melee(c.Id == "hero" ? target.Id : "hero"),
                    Attacks(c, c.Id == "hero" ? policy : Policy.Mix, config)).ToList());
            state = RoundResolver.Resolve(state, plans, dice, config).Next;

            bool heroUp = !state.Combatants[0].IsDefeated, enemiesUp = state.Combatants.Skip(1).Any(c => !c.IsDefeated);
            if (!heroUp || !enemiesUp || round == MaxRounds) return (heroUp && !enemiesUp, round);
        }
    }

    /// <summary>Attacks to queue this round out of the two that fit in 4 AP.</summary>
    private static int Attacks(CombatantState c, Policy policy, RulesConfig config)
    {
        if (config.Stamina is null || policy == Policy.AllOut) return 2;
        if (policy == Policy.Single) return 1;
        int left = c.Stamina ?? c.Profile.Stamina!.Max;
        return left > c.Profile.Stamina!.Max / 2.0 ? 2 : left > Rules.AttackCost ? 1 : 0;
    }
}
