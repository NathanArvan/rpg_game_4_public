using RpgGame.Api.Services;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>The stamina prototype's Api side (SPRINT_STAMINA_PROTOTYPE P3–P6): the switch, the wire and the feed.</summary>
public class StaminaModeTests
{
    private static AttackOutcome Attack(bool hit, int damage, DefenceResult defended = DefenceResult.None, int stamina = 0, int winded = 0,
        int before = 12) =>
        new("g", "b", ActionType.MeleeAttack, hit, damage, false, before, before - damage, false, WastedReason.None)
        { Defended = defended, StaminaDamage = stamina, WindedDamage = winded };

    [Fact]
    public void Off_ChangesNothing_AndOn_TakesDefendAway()
    {
        Assert.Null(StaminaMode.Config(false).Stamina);
        Assert.Null(StaminaMode.RulesDto(StaminaMode.Config(false)));
        Assert.Equal(1, RulesWireMapping.ApCosts()["defend"]);
        Assert.Equal("defend", Assert.Single(StaminaMode.DefaultPlan(false).Actions).Type);

        Assert.DoesNotContain("defend", RulesWireMapping.ApCosts(false, StaminaMode.Config(true)).Keys);
        Assert.Empty(StaminaMode.DefaultPlan(true).Actions); // unplanned = rests
    }

    [Fact]
    public void PlanningRows_CarryStamina_OnlyInTheMode()
    {
        var profile = TestProfiles.Catalog.Find("brute")!.Snapshot();
        Assert.Null(StaminaMode.CombatantDto(profile, 5, StaminaMode.Config(false)));
        var dto = StaminaMode.CombatantDto(profile, null, StaminaMode.Config(true))!;
        Assert.Equal((14, 14, 11, "block"), (dto.Current, dto.Max, dto.Defence, dto.DefenceKind)); // no entry = full
        Assert.Equal(-2, StaminaMode.CombatantDto(profile, -2, StaminaMode.Config(true))!.Current);
    }

    [Fact]
    public void Abilities_SayTheirStaminaCost_AndDropTheStunTheyGiveUp()
    {
        var profile = TestProfiles.Catalog.Classes.Find("vanguard")!.Abilities;
        var values = TestProfiles.Catalog.Abilities.Find(profile[0])!; // Shield Bash
        var plain = CombatantDtos.Abilities(new() { Abilities = [values] })[0];
        Assert.Null(plain.Stamina);
        Assert.Equal("stunned", Assert.Single(plain.AppliesConditions!).Condition.Id);

        var stamina = CombatantDtos.Abilities(new() { Abilities = [values] }, StaminaMode.Config(true))[0];
        Assert.Equal((5, true, true), (stamina.Stamina!.Cost, stamina.Stamina.IsAttack, stamina.Stamina.IsEffort));
        Assert.Empty(stamina.AppliesConditions!);
    }

    [Fact]
    public void Feed_SaysDodgedBlockedAndWinded()
    {
        Assert.Equal("Goblin's attack on Bram is blocked: 1 damage, −1 stamina (HP: 12 → 11)",
            ResolutionFeedFormatter.Attack(Attack(false, 1, DefenceResult.Blocked, 1), "Goblin", "Bram"));
        Assert.Equal("Goblin's attack on Bram is blocked: no damage, −1 stamina",
            ResolutionFeedFormatter.Attack(Attack(false, 0, DefenceResult.Blocked, 1), "Goblin", "Bram"));
        Assert.Equal("Kestrel dodges Goblin's attack (−2 stamina)",
            ResolutionFeedFormatter.Attack(Attack(false, 0, DefenceResult.Dodged, 2), "Goblin", "Kestrel"));
        Assert.Contains("for 8 damage (+4 winded), −2 stamina (HP: 12 → 4)",
            ResolutionFeedFormatter.Attack(Attack(true, 8, stamina: 2, winded: 4), "Goblin", "Kestrel"));
        Assert.Equal("Kestrel dodges an unseen enemy's attack (−2 stamina)",
            ResolutionFeedFormatter.UnseenAttack(Attack(false, 0, DefenceResult.Dodged, 2), "Kestrel"));
        Assert.Equal("Goblin is Winded", ResolutionFeedFormatter.StaminaChange(new StaminaChange("g", 2, -1, true, false), "Goblin"));
        Assert.Null(ResolutionFeedFormatter.StaminaChange(new StaminaChange("g", 5, 2, false, false), "Goblin"));
        Assert.Equal("Bram recovers 6 stamina", ResolutionFeedFormatter.StaminaRecovered("Bram", 6));
    }
}
