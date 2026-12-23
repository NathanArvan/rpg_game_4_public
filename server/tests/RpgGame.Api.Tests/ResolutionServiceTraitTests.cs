using RpgGame.Api.Progression;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

// Class traits (H2.1, SPRINT_H2_1 T3, T4) through ResolutionService: an always-on trait's share is named in the feed and
// carried on the wire apart from conditions and Channeling; lines without traits are unchanged.
public partial class ResolutionServiceTests
{
    [Fact]
    public async Task Trait_LastStand_FeedNamesTheTrait()
    {
        await using var s = new Scene();
        var vanguard10 = CharacterBuild.Build(
            BuildInput.Of("vanguard", 10, new Dictionary<int, string> { [10] = "trait:last_stand" }), TestProfiles.Catalog.Classes);
        var bram = s.Player("Bram", (5, 5), vanguard10, hp: vanguard10.MaxHp);
        var goblin = s.Monster("Goblin", (6, 5));
        s.Melee(goblin, bram);

        var result = await s.Run(new ScriptedDice(15, 5)); // d8 5, -1 Last Stand

        var attack = Assert.Single(Assert.Single(result.Ticks).Attacks);
        Assert.Equal($"Goblin strikes Bram for 4 damage (-1 Last Stand) (HP: {vanguard10.MaxHp} → {vanguard10.MaxHp - 4})", attack.FeedText);
        Assert.Equal((4, -1, "Last Stand", 0), (attack.Damage, attack.TraitDamage, attack.TraitDamageName, attack.ConditionDamage));
    }

    [Fact]
    public async Task Trait_AccuracyTrait_IsNamedAfterTheTarget_AndOnTheRoll()
    {
        await using var s = new Scene();
        var edge = TestProfiles.Values(melee: 0);
        edge.Traits = [new() { Id = "sentinel", Name = "Sentinel", Description = "+1 melee accuracy.",
            Modifiers = new() { Accuracy = 1, AttackKind = "melee" } }];
        var bram = s.Player("Bram", (5, 5), edge);
        var goblin = s.Monster("Goblin", (6, 5));
        s.Melee(bram, goblin);

        var result = await s.Run(new ScriptedDice(9, 3)); // 9 + 1 = 10 vs Dodge 10: a hit only thanks to the trait

        var attack = Assert.Single(Assert.Single(result.Ticks).Attacks);
        Assert.Equal("Bram strikes Goblin (+1 Sentinel) for 3 damage (HP: 20 → 17)", attack.FeedText);
        Assert.Equal((1, "Sentinel"), (attack.Roll!.TraitAccuracy, attack.Roll.TraitAccuracyName));
    }

    [Fact]
    public async Task Trait_ProfileModifierTraits_ChangeNoLine()
    {
        await using var s = new Scene();
        var kestrel = s.Player("Kestrel", (5, 5), CharacterBuild.Build(BuildInput.Of("ranger", 1), TestProfiles.Catalog.Classes));
        var goblin = s.Monster("Goblin", (5, 8));
        s.Ranged(kestrel, goblin);

        var attack = Assert.Single(Assert.Single((await s.Run(new ScriptedDice(10, 4))).Ticks).Attacks);
        Assert.Equal("Kestrel shoots at Goblin for 4 damage (HP: 20 → 16)", attack.FeedText);
        Assert.Equal((0, (string?)null), (attack.TraitDamage, attack.TraitDamageName));
    }

    [Fact]
    public async Task Trait_Ambusher_FromHiding_FeedShowsBothBonuses() // SPRINT_H2_1 T8
    {
        await using var s = new Scene();
        var rogue1 = CharacterBuild.Build(BuildInput.Of("rogue", 1), TestProfiles.Catalog.Classes); // melee +2, d4, Ambusher
        var wren = s.Player("Wren", (5, 5), rogue1, hp: rogue1.MaxHp);
        var goblin = s.Monster("Goblin", (6, 5));
        s.Hidden.Add(wren);
        s.Melee(wren, goblin);

        var result = await s.Run(new ScriptedDice(4, 3)); // 4 + 2 + 2 ambush + 2 Ambusher = 10 vs Dodge 10; d4 3 + 2

        var attack = Assert.Single(Assert.Single(result.Ticks).Attacks);
        Assert.Equal("Wren strikes Goblin (+4 ambush) for 5 damage (+2 ambush) (HP: 20 → 15)", attack.FeedText);
        Assert.Equal((5, 2, 4), (attack.Damage, attack.AmbushDamage, attack.Roll!.AmbushAccuracy));
    }
}
