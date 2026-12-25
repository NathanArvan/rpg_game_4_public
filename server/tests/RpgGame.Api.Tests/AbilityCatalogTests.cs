using RpgGame.Api.Abilities;
using RpgGame.Api.CombatProfiles;
using RpgGame.Api.QuickBattle;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>The ability catalog (3B.3): loading, validation, loadouts and mapping to the rules engine.</summary>
public class AbilityCatalogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("abilities-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string file, string json)
    {
        var path = Path.Combine(_dir, file);
        File.WriteAllText(path, json);
        return path;
    }

    private const string Strike = """
        { "id": "strike", "name": "Strike", "ap": 3, "cooldown": 2,
          "target": { "kind": "combatant", "filter": "enemy", "range": 1 },
          "effects": [ { "kind": "attack", "roll": "melee", "damage": { "bonus": 2 } } ] }
        """;

    [Fact]
    public void ShippedLeyAbilities_MapTheirChanneledEffects()
    {
        // 3M.5 (SPRINT_3M M19): Firebolt burns longer on flame 3, Mend leaves Regenerating on life 3, Ley Burst needs Channeling.
        var catalog = TestProfiles.Catalog.Abilities;
        var firebolt = AbilityMapping.ToRules(catalog.Find("firebolt")!);
        Assert.Equal((3, "flame"), (firebolt.Channeled!.MinPower, firebolt.Channeled.Aspect));
        var burn = Assert.IsType<ApplyConditionEffect>(Assert.Single(firebolt.Channeled.Effects));
        Assert.Equal(("burning", 2, true), (burn.Condition.Id, burn.Duration, burn.RequiresHit));
        Assert.False(firebolt.RequiresChanneling);

        var mend = AbilityMapping.ToRules(catalog.Find("mend")!);
        Assert.Contains("life", mend.Tags);
        var regen = Assert.IsType<ApplyConditionEffect>(Assert.Single(mend.Channeled!.Effects));
        Assert.Equal(("regenerating", false), (regen.Condition.Id, regen.RequiresHit));

        var burst = AbilityMapping.ToRules(catalog.Find("ley_burst")!);
        Assert.True(burst.RequiresChanneling);
        Assert.Empty(burst.Effects);
        Assert.Equal(new AttackEffect(AttackKind.None, new DamageSpec(DamageDie.D6, 2)), Assert.Single(burst.Channeled!.Effects));
    }

    [Fact]
    public void ShippedAbilities_Load_AndMapToTheRulesEngine()
    {
        var catalog = TestProfiles.Catalog.Abilities;
        var strike = catalog.Find("power_strike")!;
        Assert.Equal(("Power Strike", 3, 2), (strike.Name, strike.ApCost, strike.Cooldown));

        var rules = AbilityMapping.ToRules(strike);
        Assert.Equal(new Targeting(TargetKind.Combatant, TargetFilter.Enemy, 1), rules.Targeting);
        Assert.Equal(new AttackEffect(AttackKind.Melee, new DamageSpec(null, 4)), Assert.Single(rules.Effects));

        var firebolt = AbilityMapping.ToRules(catalog.Find("firebolt")!);
        Assert.Equal(new DamageSpec(DamageDie.D8, 1), ((AttackEffect)firebolt.Effects[0]).Damage);
        Assert.Contains("spell", firebolt.Tags);
    }

    [Fact]
    public void ShippedProfiles_HaveTheirLoadouts()
    {
        string[] Ids(string profile) => TestProfiles.Catalog.Find(profile)!.Abilities.Select(a => a.Id).ToArray();
        Assert.Equal(["power_strike", "cleave"], Ids("bruiser"));
        Assert.Equal(["power_strike", "charge"], Ids("brute"));
        Assert.Equal(["mend", "dash", "charge"], Ids("skirmisher"));
        Assert.Equal(["twin_shot", "dash", "hide"], Ids("scout"));
        Assert.Empty(Ids("grunt"));
    }

    [Fact]
    public void ShippedMultiTargetAndHealAbilities_MapToTheRulesEngine()
    {
        var catalog = AbilityCatalog.FromAppDirectory();
        var cleave = AbilityMapping.ToRules(catalog.Find("cleave")!);
        Assert.Equal(new Targeting(TargetKind.Auto, TargetFilter.Enemy, 1), cleave.Targeting);
        var twin = AbilityMapping.ToRules(catalog.Find("twin_shot")!);
        Assert.Equal(new Targeting(TargetKind.Combatants, TargetFilter.Enemy, 8, Count: 2), twin.Targeting);
        var mend = AbilityMapping.ToRules(catalog.Find("mend")!);
        Assert.Equal(new Targeting(TargetKind.Combatant, TargetFilter.Ally, 3, IncludeSelf: true), mend.Targeting);
        Assert.Equal(new HealEffect(DamageDie.D6, 2, CanRevive: true), Assert.Single(mend.Effects));
    }

    [Fact]
    public void ShippedMovementAbilities_MapToTheRulesEngine()
    {
        var catalog = AbilityCatalog.FromAppDirectory();
        var dash = AbilityMapping.ToRules(catalog.Find("dash")!);
        Assert.Equal(new Targeting(TargetKind.Self, TargetFilter.Ally, 0), dash.Targeting);
        Assert.Equal(new MoveEffect(MoveTo.Cell, 3, UsesMovementBudget: false), Assert.Single(dash.Effects));
        Assert.True(dash.NeedsCell);

        var charge = AbilityMapping.ToRules(catalog.Find("charge")!);
        Assert.Equal(new Targeting(TargetKind.Combatant, TargetFilter.Enemy, 6), charge.Targeting);
        Assert.Equal(new MoveEffect(MoveTo.Target, 6, UsesMovementBudget: true), charge.Effects[0]);
        Assert.Equal(new DamageSpec(BonusIfMoved: new MovedBonus(2, 3)), ((AttackEffect)charge.Effects[1]).Damage);
    }

    [Fact]
    public void ShippedPreparedReactions_MapToTheRulesEngine()
    {
        // 3B.6 PR 2: Brace and Overwatch are prepared, target whoever triggered them, and carry their trigger.
        var catalog = AbilityCatalog.FromAppDirectory();
        var brace = AbilityMapping.ToRules(catalog.Find("brace")!);
        Assert.True(brace.IsPrepared);
        Assert.Equal(new ReactionTrigger(TriggerKind.EnemyEntersReach), brace.Trigger);
        Assert.Equal(new Targeting(TargetKind.Trigger, TargetFilter.Enemy, 0), brace.Targeting);
        Assert.Equal(new AttackEffect(AttackKind.Melee, new DamageSpec(Bonus: 2)), Assert.Single(brace.Effects));

        var overwatch = AbilityMapping.ToRules(catalog.Find("overwatch")!);
        Assert.Equal(new ReactionTrigger(TriggerKind.EnemyMovesWithin, 6), overwatch.Trigger);
        Assert.Equal(new AttackEffect(AttackKind.Ranged, DamageSpec.Weapon), Assert.Single(overwatch.Effects));

        Assert.Null(AbilityMapping.ToRules(catalog.Find("power_strike")!).Trigger);
    }

    [Fact]
    public void ShippedHide_MapsToTheRulesEngine()
    {
        // 3C PR 4, SPRINT_3C H2: Hide is 1 AP, cooldown 2, targets the user and has one hide effect.
        var hide = AbilityMapping.ToRules(AbilityCatalog.FromAppDirectory().Find("hide")!);
        Assert.Equal((1, 2), (hide.ApCost, hide.Cooldown));
        Assert.Equal(TargetKind.Self, hide.Targeting.Kind);
        Assert.IsType<HideEffect>(Assert.Single(hide.Effects));
        Assert.False(hide.IsPrepared);
    }

    [Fact]
    public void ShippedAttackReactions_MapToTheRulesEngine()
    {
        // 3B.6 PR 3: Parry (attacked, melee: +4 Dodge) and Intercept (ally attacked within 1: redirect) target themselves.
        var catalog = AbilityCatalog.FromAppDirectory();
        var parry = AbilityMapping.ToRules(catalog.Find("parry")!);
        Assert.True(parry.IsPrepared);
        Assert.Equal(new ReactionTrigger(TriggerKind.Attacked, AttackKind: AttackKind.Melee), parry.Trigger);
        Assert.Equal(TargetKind.Self, parry.Targeting.Kind);
        Assert.Equal(new ModifyIncomingEffect(4), Assert.Single(parry.Effects));
        Assert.Equal((1, 1), (parry.ApCost, parry.Cooldown));

        var intercept = AbilityMapping.ToRules(catalog.Find("intercept")!);
        Assert.Equal(new ReactionTrigger(TriggerKind.AllyAttacked, 1), intercept.Trigger);
        Assert.IsType<RedirectEffect>(Assert.Single(intercept.Effects));
        Assert.Equal((1, 2), (intercept.ApCost, intercept.Cooldown));
    }

    [Fact]
    public void HealWithOnlyABonus_HasNoDie()
    {
        var a = Assert.Single(AbilityCatalog.Load(Write("abilities.json", """
            { "abilities": [ { "id": "salve", "name": "Salve", "ap": 1, "target": { "kind": "combatant", "filter": "ally", "range": 1 },
              "effects": [ { "kind": "heal", "amount": { "bonus": 3 }, "canRevive": false } ] } ] }
            """)));
        Assert.Equal(new HealEffect(null, 3, CanRevive: false), AbilityMapping.ToRules(a).Effects.Single());
    }

    [Fact]
    public void OptionalFields_Default()
    {
        var a = Assert.Single(AbilityCatalog.Load(Write("abilities.json", $$"""{ "abilities": [ {{Strike}} ] }""")));
        Assert.Equal(("", 0, false), (a.Description, a.Effects[0].AccuracyBonus, a.Target.IncludeSelf));
        Assert.Equal(("weapon", 2, 1), (a.Effects[0].Damage!.Die, a.Effects[0].Damage!.Bonus, a.Effects[0].Damage!.Multiplier));
        Assert.Empty(a.Tags);
    }

    [Theory]
    [InlineData("""{ "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'id'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 0, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'ap'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "cooldown": -1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'cooldown'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'target'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "a \"self\" ability can't attack")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self", "filter": "enemy" }, "effects": [ { "kind": "move", "to": "cell", "maxCells": 3 } ] }""", "doesn't take a target 'filter'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "move", "to": "home", "maxCells": 3 } ] }""", "'to'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "move", "to": "cell", "maxCells": 0 } ] }""", "'maxCells'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "move", "to": "cell", "maxCells": 3, "path": "teleport" } ] }""", "'path'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "move", "to": "cell", "maxCells": 3 }, { "kind": "move", "to": "cell", "maxCells": 3 } ] }""", "only once")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 4 }, "effects": [ { "kind": "move", "to": "cell", "maxCells": 3 } ] }""", "needs a \"self\" or \"auto\" target kind")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "move", "to": "target", "maxCells": 3 } ] }""", "needs a \"combatant\" target kind")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee", "damage": { "bonusIfMoved": { "minCells": 2, "bonus": 3 } } } ] }""", "needs a \"move\" effect")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 4 }, "effects": [ { "kind": "move", "to": "target", "maxCells": 3 }, { "kind": "attack", "roll": "melee", "damage": { "bonusIfMoved": { "minCells": 0, "bonus": 3 } } } ] }""", "'bonusIfMoved'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "cell", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "isn't supported yet")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatants", "filter": "enemy", "range": 4 }, "effects": [ { "kind": "attack", "roll": "ranged" } ] }""", "'count' between 1 and")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "auto", "filter": "enemy", "range": 1, "count": 0 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'count' must be at least 1")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1, "includeSelf": true }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'includeSelf'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "heal", "amount": { "bonus": 2 } } ] }""", "a heal can't target enemies")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "ally", "range": 1 }, "effects": [ { "kind": "heal" } ] }""", "a heal needs an amount")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "ally", "range": 1 }, "effects": [ { "kind": "heal", "amount": { "die": "lots" } } ] }""", "amount 'die'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "foes", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'filter'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 0 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'range'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [] }""", "'effects'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "fly" } ] }""", "unknown effect kind 'fly'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "kick" } ] }""", "'roll'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee", "damage": { "die": "2d6" } } ] }""", "'die'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee", "damage": { "multiplier": 0 } } ] }""", "'multiplier'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "charges": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "'charges'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "passive", "target": { "kind": "self" }, "effects": [ { "kind": "move", "to": "cell", "maxCells": 1 } ] }""", "'activation'")]
    // Prepared reactions (3B.6 PR 2).
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "target": { "kind": "trigger" }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "needs a 'trigger'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "trigger": { "kind": "enemy_enters_reach" }, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "only a prepared ability takes a 'trigger'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "enemy_sneezes" }, "target": { "kind": "trigger" }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "unknown trigger 'enemy_sneezes'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "attacked" }, "target": { "kind": "trigger" }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "can only be \"modify_incoming\"")]
    // Attack triggers (3B.6 PR 3).
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "attacked" }, "target": { "kind": "trigger" }, "effects": [ { "kind": "modify_incoming", "dodge": 4 } ] }""", "targets \"self\"")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "attacked" }, "target": { "kind": "self" }, "effects": [ { "kind": "modify_incoming", "dodge": 0 } ] }""", "'dodge' must be between 1 and 10")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "attacked", "attackKind": "spell" }, "target": { "kind": "self" }, "effects": [ { "kind": "modify_incoming", "dodge": 4 } ] }""", "'attackKind' must be")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "attacked", "range": 2 }, "target": { "kind": "self" }, "effects": [ { "kind": "modify_incoming", "dodge": 4 } ] }""", "takes no 'range'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "ally_attacked", "attackKind": "melee" }, "target": { "kind": "self" }, "effects": [ { "kind": "redirect" } ] }""", "only applies to \"attacked\"")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "ally_attacked" }, "target": { "kind": "self" }, "effects": [ { "kind": "modify_incoming", "dodge": 4 } ] }""", "can only be \"redirect\"")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "ally_attacked" }, "target": { "kind": "self" }, "effects": [ { "kind": "redirect" }, { "kind": "redirect" } ] }""", "takes one \"redirect\" effect")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "enemy_enters_reach" }, "target": { "kind": "trigger" }, "effects": [ { "kind": "redirect" } ] }""", "can only be \"attack\"")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "modify_incoming", "dodge": 4 } ] }""", "only for prepared abilities")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "enemy_moves_within" }, "target": { "kind": "trigger" }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "needs a 'range'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "enemy_enters_reach", "range": 2 }, "target": { "kind": "trigger" }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "takes no 'range'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "trigger" }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "only for prepared abilities")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "enemy_enters_reach" }, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ] }""", "targets \"trigger\"")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "enemy_enters_reach" }, "target": { "kind": "trigger" }, "effects": [ { "kind": "move", "to": "target", "maxCells": 1 } ] }""", "can only be \"attack\"")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ], "resonanceScaling": { "flame": {} } }""", "'resonanceScaling' is gone")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ], "channeled": { "minPower": 2, "aspect": "shadow", "effects": [ { "kind": "attack", "roll": "melee" } ] } }""", "'shadow' isn't an aspect")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ], "channeled": { "minPower": 5, "effects": [ { "kind": "attack", "roll": "melee" } ] } }""", "'minPower' must be between 1 and 4")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ], "channeled": { "minPower": 1, "effects": [] } }""", "channeled 'effects' must list at least one")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "enemy", "range": 1 }, "effects": [ { "kind": "attack", "roll": "melee" } ], "channeled": { "minPower": 1, "effects": [ { "kind": "move", "to": "target", "maxCells": 2 } ] } }""", "can't be channeled")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "auto", "filter": "enemy", "range": 1 }, "effects": [], "requiresChanneling": true }""", "'requiresChanneling' needs a \"channeled\" block")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "auto", "filter": "enemy", "range": 1 }, "effects": [] }""", "'effects' must list at least one")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "heal", "amount": { "bonus": 1 } } ], "channeled": { "minPower": 1, "effects": [ { "kind": "attack", "roll": "none" } ] } }""", "can't attack")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "activation": "prepared", "trigger": { "kind": "enemy_enters_reach" }, "target": { "kind": "trigger" }, "effects": [ { "kind": "attack", "roll": "melee" } ], "channeled": { "minPower": 1, "effects": [ { "kind": "attack", "roll": "melee" } ] } }""", "a prepared ability can't have a \"channeled\" block")]
    // Hide (3C PR 4).
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "ally", "range": 1 }, "effects": [ { "kind": "hide" } ] }""", "a \"hide\" effect needs a \"self\" target kind")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "hide" } ], "channeled": { "minPower": 1, "effects": [ { "kind": "hide" } ] } }""", "can't be channeled")]
    // Restore stamina (stamina prototype PR 3).
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "combatant", "filter": "ally", "range": 1 }, "effects": [ { "kind": "restore_stamina", "amount": { "bonus": 4 } } ] }""", "needs an active ability with a \"self\" target kind")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "restore_stamina", "amount": { "die": "d4", "bonus": 1 } } ] }""", "'bonus' of at least 1 and no 'die'")]
    [InlineData("""{ "id": "x", "name": "X", "ap": 1, "target": { "kind": "self" }, "effects": [ { "kind": "restore_stamina" } ] }""", "'bonus' of at least 1 and no 'die'")]
    public void BrokenAbility_FailsWithTheFileAndAbility(string ability, string expected)
    {
        var path = Write("abilities.json", $$"""{ "abilities": [ {{ability}} ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => AbilityCatalog.Load(path));
        Assert.Contains("abilities.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void DuplicateIds_AreRejected()
    {
        var path = Write("abilities.json", $$"""{ "abilities": [ {{Strike}}, {{Strike}} ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => AbilityCatalog.FromFile(path));
        Assert.Contains("'strike'", ex.Message);
    }

    // ----- Upgrades (H2.1, SPRINT_H2_1 K4) -----

    [Fact]
    public void ShippedUpgrades_NameTheirBase_AndTheEngineNeverSeesTheField()
    {
        var catalog = TestProfiles.Catalog.Abilities;
        Assert.Equal("twin_shot", catalog.BaseOf("twin_shot_2"));
        Assert.Equal("Twin Shot II", catalog.Find("twin_shot_2")!.Name);
        Assert.Null(catalog.BaseOf("twin_shot"));
        Assert.True(catalog.Replaces("volley_2", "volley"));
        Assert.False(catalog.Replaces("volley", "volley_2"));
        // An upgrade is an ordinary ability in Rules, with its own numbers.
        var rules = AbilityMapping.ToRules(catalog.Find("twin_shot_2")!);
        Assert.Equal("twin_shot_2", rules.Id);
    }

    [Theory]
    [InlineData("\"upgrades\": \"nothing\"", "'upgrades' names an unknown ability 'nothing'")]
    [InlineData("\"upgrades\": \"strike_2\"", "goes round in a circle")]
    public void BrokenUpgrade_StopsStartup(string upgrades, string expected)
    {
        var strike2 = Strike.Replace("\"id\": \"strike\"", "\"id\": \"strike_2\", \"upgrades\": \"strike\"");
        var strike = Strike.Replace("\"id\": \"strike\"", $"\"id\": \"strike\", {upgrades}");
        var path = Write("abilities.json", $$"""{ "abilities": [ {{strike}}, {{strike2}} ] }""");
        Assert.Contains(expected, Assert.Throws<InvalidDataException>(() => AbilityCatalog.FromFile(path)).Message);
    }

    [Fact]
    public void ProfileWithAnUpgrade_StopsStartup()
    {
        var strike2 = Strike.Replace("\"id\": \"strike\"", "\"id\": \"strike_2\", \"upgrades\": \"strike\"");
        var abilities = AbilityCatalog.FromFile(Write("abilities.json", $$"""{ "abilities": [ {{Strike}}, {{strike2}} ] }"""));
        var profiles = Write("profiles.json", """
            { "profiles": [
                { "id": "skirmisher", "name": "S", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4", "abilities": ["strike_2"] },
                { "id": "grunt", "name": "G", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4" } ] }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => CombatProfileCatalog.FromFile(profiles, abilities));
        Assert.Contains("skirmisher: 'strike_2' is an upgrade (of 'strike')", ex.Message);
    }

    [Fact]
    public void ProfileWithAnUnknownAbility_StopsStartup()
    {
        var abilities = AbilityCatalog.FromFile(Write("abilities.json", $$"""{ "abilities": [ {{Strike}} ] }"""));
        var profiles = Write("profiles.json", """
            { "profiles": [
                { "id": "skirmisher", "name": "S", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4", "abilities": ["strike", "fly"] },
                { "id": "grunt", "name": "G", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4" } ] }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => CombatProfileCatalog.FromFile(profiles, abilities));
        Assert.Contains("skirmisher", ex.Message);
        Assert.Contains("'fly'", ex.Message);
    }

    [Fact]
    public void PresetAbilities_ReplaceTheProfileLoadout()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "presets")).FullName;
        File.WriteAllText(Path.Combine(dir, "duel.json"), """
            { "id": "duel", "name": "Duel", "combatants": [
                { "name": "Mage",  "side": "party", "profile": "scout",   "abilities": ["firebolt"], "at": [0, 0] },
                { "name": "Plain", "side": "party", "profile": "bruiser", "abilities": [], "at": [2, 0] },
                { "name": "Ogre",  "side": "enemy", "profile": "brute",   "at": [0, 1] } ] }
            """);
        var combatants = Assert.Single(new BattlePresetCatalog(dir, TestProfiles.Catalog).All).Combatants;
        Assert.Equal(["firebolt"], combatants.Single(c => c.Name == "Mage").Profile.Abilities!.Select(a => a.Id));
        Assert.Empty(combatants.Single(c => c.Name == "Plain").Profile.Abilities!);
        Assert.Equal(["power_strike", "charge"], combatants.Single(c => c.Name == "Ogre").Profile.Abilities!.Select(a => a.Id));
    }

    [Fact]
    public void PresetWithAnUnknownAbility_FailsWithTheFileName()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "presets")).FullName;
        File.WriteAllText(Path.Combine(dir, "duel.json"), """
            { "id": "duel", "name": "Duel", "combatants": [
                { "name": "Mage", "side": "party", "profile": "scout", "abilities": ["meteor"], "at": [0, 0] },
                { "name": "Ogre", "side": "enemy", "profile": "brute", "at": [0, 1] } ] }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(dir, TestProfiles.Catalog));
        Assert.Contains("duel.json", ex.Message);
        Assert.Contains("'meteor'", ex.Message);
    }

    [Fact]
    public void AbilitiesPreset_KeepsAGoblinNextToTheBruiser_ForTheE2ETest()
    {
        var preset = BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog).Find("abilities")!;
        var bruiser = preset.Combatants.Single(c => c.Name == "Bruiser");
        Assert.Contains(preset.Combatants, c => c.Side == "enemy"
            && Math.Max(Math.Abs(c.X - bruiser.X), Math.Abs(c.Y - bruiser.Y)) == 1);
        Assert.Equal(["power_strike", "cleave"], bruiser.Profile.Abilities!.Select(a => a.Id));
    }

    [Fact]
    public void AbilitiesPreset_SetsUpTheCleaveAndMendE2ETests()
    {
        var preset = BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog).Find("abilities")!;
        static int Distance(PresetCombatant a, PresetCombatant b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        var bruiser = preset.Combatants.Single(c => c.Name == "Bruiser");
        Assert.True(preset.Combatants.Count(c => c.Side == "enemy" && Distance(c, bruiser) == 1) >= 2, "two goblins next to the Bruiser, for Cleave");

        var skirmisher = preset.Combatants.Single(c => c.Name == "Skirmisher");
        var scout = preset.Combatants.Single(c => c.Name == "Scout");
        Assert.True(scout.StartHp < scout.Profile.MaxHp, "the Scout starts hurt");
        Assert.True(Distance(scout, skirmisher) <= 3, "the hurt Scout is within Mend's range of the Skirmisher");
        Assert.Contains(preset.Combatants, c => c.Side == "enemy" && c.Profile.Abilities!.Any(a => a.Id == "mend"));
    }

    [Fact]
    public void PresetStartHp_MustFitMaxHp()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "presets")).FullName;
        File.WriteAllText(Path.Combine(dir, "hurt.json"), """
            { "id": "hurt", "name": "Hurt", "combatants": [
                { "name": "Scout", "side": "party", "profile": "scout", "startHp": 99, "at": [0, 0] },
                { "name": "Ogre",  "side": "enemy", "profile": "brute", "at": [0, 1] } ] }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(dir, TestProfiles.Catalog));
        Assert.Contains("'startHp'", ex.Message);
    }
}
